using Microsoft.ClearScript;
using System;
using System.Collections.Generic;
using System.Reflection;

namespace BetterGenshinImpact.Helpers;

public class ScriptObjectConverter
{
    public static T ConvertTo<T>(ScriptObject source)
    {
        T result = Activator.CreateInstance<T>();
        Type type = typeof(T);

        foreach (PropertyInfo property in type.GetProperties())
        {
            // Supports PascalCase and camelCase
            DealWithProperty(source, property, char.ToLower(property.Name[0]) + property.Name[1..], result);
            DealWithProperty(source, property, char.ToUpper(property.Name[0]) + property.Name[1..], result);
        }

        return result;
    }

    private static void DealWithProperty<T>(ScriptObject source, PropertyInfo property, string propertyName, T result)
    {
        if (source[propertyName] is not Undefined && source[propertyName] != null)
        {
            object value = source.GetProperty(propertyName);

            if (property.PropertyType.IsPrimitive || property.PropertyType == typeof(string))
            {
                property.SetValue(result, Convert.ChangeType(value, property.PropertyType));
            }
            else
            {
                MethodInfo method = typeof(ScriptObjectConverter).GetMethod("ConvertTo")!.MakeGenericMethod(property.PropertyType);
                object? nestedValue = method.Invoke(null, [value]);
                property.SetValue(result, nestedValue);
            }
        }
    }

    public static T GetValue<T>(ScriptObject source, string propertyName, T defaultValue)
    {
        if (source[propertyName] is not Undefined && source[propertyName] != null)
        {
            object v8Value = source.GetProperty(propertyName);

            if (TryMap(v8Value, out T value))
            {
                return value;
            }
        }
        return defaultValue;
    }

    /// <summary>
    /// <para>applies overloads of collections</para>
    /// If <paramref name="propertyName"/> fails to parse, return null;
    /// If parsing of a collection element fails, the element will be skipped, thus potentially returning an empty collection
    /// <para> only supports one level of collection, <typeparamref name="T"/> can no longer be a collection </para>
    /// <para>Avoid reflection and enjoy a healthy life</para>
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <param name="source"></param>
    /// <param name="propertyName"></param>
    /// <returns></returns>
    public static IEnumerable<T>? GetValue<T>(ScriptObject source, string propertyName)
    {
        if (source[propertyName] is not Undefined && source[propertyName] != null)
        {
            object v8Value = source.GetProperty(propertyName);

            return TryMap<T>(v8Value);
        }
        return null;
    }

    /// <summary>
    /// Try converting ClearScript's type to a common type
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <param name="v8Value"></param>
    /// <param name="value"></param>
    /// <returns></returns>
    private static bool TryMap<T>(object v8Value, out T value)
    {
        Type type = typeof(T);
        type = Nullable.GetUnderlyingType(type) ?? type;

        if (type.IsEnum)
        {
            // crunch numbers
            if (v8Value is int intValue)
            {
                if (Enum.IsDefined(type, intValue))
                {
                    value = (T)Enum.ToObject(type, intValue);
                    return true;
                }
                else
                {
                    value = default!;
                    return false;
                }
            }
            // Process strings
            else if (v8Value is string strValue)
            {
                if (Enum.TryParse(type, strValue, ignoreCase: true, out object? parsedEnum))
                {
                    value = (T)parsedEnum;
                    return true;
                }
                else
                {
                    value = default!;
                    return false;
                }
            }
        }

        value = (T)v8Value;
        return true;
    }

    /// <summary>
    /// Try to convert ClearScript's V8Array type into a common generic collection type
    /// If parsing of a collection element fails, the element will be skipped so that a collection is always returned
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <param name="v8Value"></param>
    /// <returns></returns>
    private static IEnumerable<T> TryMap<T>(object v8Value)
    {
        Type elementType = typeof(T);
        var iList = (System.Collections.IList)v8Value;  // Although V8Array is a private type that cannot be obtained, it implements IList and can be operated according to this interface.

        Type listType = typeof(List<>).MakeGenericType(elementType);
        System.Collections.IList list = (System.Collections.IList)Activator.CreateInstance(listType)!;
        foreach (var elementV8Value in iList)
        {
            if (TryMap(elementV8Value, out T elementValue))
            {
                list.Add(elementValue);
            }
        }

        return (IEnumerable<T>)list;
    }
}
