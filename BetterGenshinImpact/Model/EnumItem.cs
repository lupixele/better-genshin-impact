using System;
using BetterGenshinImpact.Helpers.Extensions;

namespace BetterGenshinImpact.Model;

public class EnumItem<T> where T : Enum
{
    public T Value { get; set; }
    public string DisplayName { get; set; }
    public int Order { get; set; }
    public string EnumName => Value.ToString();

    // Provide a static factory method to create instances
    public static EnumItem<T> Create(T value)
    {
        return new EnumItem<T>
        {
            Value = value,
            DisplayName = value.GetDescription(), // Use extension method to get Description
            Order = value.GetOrder()
        };
    }


}
