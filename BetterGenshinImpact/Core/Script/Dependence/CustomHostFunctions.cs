using Microsoft.ClearScript;
using System;
using System.Reflection;

namespace BetterGenshinImpact.Core.Script.Dependence;

public class CustomHostFunctions : HostFunctions
{
    /// <summary>
    /// Creates a jagged array variable of specified dimensions
    /// </summary>
    /// <typeparam name="T">Array element type</typeparam>
    /// <param name="dimensions">Array dimension</param>
    /// <returns>Jagged array variable</returns>
    public object NewVarOfArr<T>(int dimensions)
    {
        try
        {
            Type arrayType = typeof(T);
            for (int i = 0; i < dimensions; i++)
            {
                arrayType = arrayType.MakeArrayType();
            }

            MethodInfo newVarMethod = typeof(HostFunctions).GetMethod(nameof(newVar))!;
            MethodInfo genericMethod = newVarMethod.MakeGenericMethod(arrayType);
            return genericMethod.Invoke(this, new object?[] { null })!;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Failed to create array with dimension {dimensions}: {ex.Message}", ex);
        }
    }
}
