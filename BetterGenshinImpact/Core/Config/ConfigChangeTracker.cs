using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace BetterGenshinImpact.Core.Config;

/// <summary>
/// Recursively track changes to all <see cref="INotifyPropertyChanged"/> / <see cref="INotifyCollectionChanged"/> nodes in the configuration object graph.
/// <para>
/// Subscriptions are incremental and idempotent:
/// 1. The visited object is recorded in <see cref="ConditionalWeakTable{TKey,TValue}"/>. The same object is only subscribed once, which is naturally anti-loop and does not prevent GC;
/// 2. When attributes are replaced as a whole with new objects and new elements are added to the collection, only newly appearing objects are subscribed;
/// 3. The replaced old objects do not actively unsubscribe, and if they trigger events later, it will only be one more harmless change callback.
/// </para>
/// <para>
/// No full rescan: The sub-configuration on the root node is an automatic attribute without notification and may be temporarily replaced during runtime (for example, the Leyline Flower task temporarily replaces AutoFightConfig).
/// Full rescan will hang the tracking on the temporary object.
/// </para>
/// The callback is executed synchronously on the thread that triggered the event.
/// </summary>
internal sealed class ConfigChangeTracker
{
    /// <summary>
    /// Upper limit of recursion depth, object graph to defend against anomalies
    /// </summary>
    private const int MaxDepth = 32;

    private static readonly object Marker = new();

    /// <summary>
    /// Attributes that can be tracked down for each type (indexed by attribute name)
    /// </summary>
    private static readonly ConcurrentDictionary<Type, Dictionary<string, PropertyInfo>> TrackablePropertyCache = new();

    private readonly ConditionalWeakTable<object, object> _tracked = new();
    private readonly object _trackedLocker = new();
    private readonly Action<object> _onChanged;

    /// <param name="onChanged">Callback when any node changes, the parameter is the object that triggered the event (the object to which the attribute belongs or the collection itself) </param>
    public ConfigChangeTracker(Action<object> onChanged)
    {
        _onChanged = onChanged;
    }

    /// <summary>
    /// Start tracing from the root node
    /// </summary>
    public void Track(object root)
    {
        Visit(root, 0);
    }

    private void Visit(object? node, int depth)
    {
        if (node == null || depth > MaxDepth || !IsTrackableInstance(node))
        {
            return;
        }

        lock (_trackedLocker)
        {
            if (_tracked.TryGetValue(node, out _))
            {
                return;
            }

            _tracked.Add(node, Marker);
        }

        if (node is INotifyPropertyChanged npc)
        {
            npc.PropertyChanged += OnPropertyChanged;
        }

        if (node is INotifyCollectionChanged ncc)
        {
            ncc.CollectionChanged += OnCollectionChanged;
        }

        VisitChildren(node, depth);
    }

    private void VisitChildren(object node, int depth)
    {
        VisitItems(node, depth);

        if (node is not INotifyPropertyChanged)
        {
            // Only expand properties downward along the notifiable object. Ordinary POCOs (such as GiTpPosition) do not have change notifications, and there may be computed properties that will throw exceptions.
            return;
        }

        foreach (var property in GetTrackableProperties(node.GetType()).Values)
        {
            Visit(TryGetValue(property, node), depth + 1);
        }
    }

    private void VisitItems(object node, int depth)
    {
        if (node is string)
        {
            return;
        }

        try
        {
            switch (node)
            {
                case IDictionary dictionary:
                    // Make a copy first to shorten the conflict window with concurrent modifications by other threads.
                    foreach (var value in dictionary.Values.Cast<object?>().ToArray())
                    {
                        Visit(value, depth + 1);
                    }

                    break;
                case IEnumerable enumerable:
                    foreach (var item in enumerable.Cast<object?>().ToArray())
                    {
                        Visit(item, depth + 1);
                    }

                    break;
            }
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            // Other threads are modifying the collection, doing their best: new elements will be oversubscribed on the next CollectionChanged or property replacement
        }
    }

    private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender == null)
        {
            return;
        }

        if (string.IsNullOrEmpty(e.PropertyName))
        {
            // Convention: an empty attribute name indicates that all attributes have changed
            VisitChildren(sender, 0);
        }
        else if (GetTrackableProperties(sender.GetType()).TryGetValue(e.PropertyName, out var property))
        {
            // Sub-objects may be replaced as a whole and new values ​​subscribed.
            Visit(TryGetValue(property, sender), 0);
        }

        _onChanged(sender);
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (sender == null)
        {
            return;
        }

        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            VisitItems(sender, 0);
        }
        else if (e.NewItems != null)
        {
            foreach (var item in e.NewItems)
            {
                Visit(item, 0);
            }
        }

        _onChanged(sender);
    }

    private static object? TryGetValue(PropertyInfo property, object owner)
    {
        try
        {
            return property.GetValue(owner);
        }
        catch
        {
            // Computed properties may throw exceptions (such as relying on uninitialized data), just skip it
            return null;
        }
    }

    /// <summary>
    /// Only track reference type instances that may generate change notifications or contain notifiable elements
    /// </summary>
    private static bool IsTrackableInstance(object node)
    {
        if (node is string or Delegate or MemberInfo || node.GetType().IsValueType)
        {
            return false;
        }

        return node is INotifyPropertyChanged or INotifyCollectionChanged or IEnumerable;
    }

    private static Dictionary<string, PropertyInfo> GetTrackableProperties(Type type)
    {
        return TrackablePropertyCache.GetOrAdd(type, static t => t
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(IsTrackableProperty)
            // When a derived class uses new to hide a base class attribute, an attribute with the same name will appear. Just take the first (most derived) one.
            .GroupBy(p => p.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal));
    }

    private static bool IsTrackableProperty(PropertyInfo property)
    {
        if (property.GetMethod is not { IsPublic: true } || property.GetIndexParameters().Length > 0)
        {
            return false;
        }

        var propertyType = property.PropertyType;
        if (propertyType.IsValueType || propertyType == typeof(string) || typeof(Delegate).IsAssignableFrom(propertyType))
        {
            return false;
        }

        // Properties that do not participate in serialization do not belong to the configuration content
        var jsonIgnore = property.GetCustomAttribute<JsonIgnoreAttribute>();
        return jsonIgnore is not { Condition: JsonIgnoreCondition.Always };
    }
}
