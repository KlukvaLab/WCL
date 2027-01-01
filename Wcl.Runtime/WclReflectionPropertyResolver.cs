using System.Reflection;

namespace Wcl.Runtime;

/// <summary>Resolves public instance properties without ambiguous inherited-name lookup.</summary>
internal static class WclReflectionPropertyResolver
{
    public static PropertyInfo? FindPublicInstanceProperty(Type type, string name)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentException.ThrowIfNullOrEmpty(name);

        for (var current = type; current is not null; current = current.BaseType)
        {
            var property = current
                .GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(candidate => string.Equals(candidate.Name, name, StringComparison.Ordinal))
                .OrderBy(candidate => candidate.GetIndexParameters().Length == 0 ? 0 : 1)
                .FirstOrDefault();
            if (property is not null)
                return property;
        }

        if (!type.IsInterface)
            return null;

        foreach (var contract in type.GetInterfaces())
        {
            var property = contract
                .GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(candidate => string.Equals(candidate.Name, name, StringComparison.Ordinal))
                .OrderBy(candidate => candidate.GetIndexParameters().Length == 0 ? 0 : 1)
                .FirstOrDefault();
            if (property is not null)
                return property;
        }

        return type
            .GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Where(candidate => string.Equals(candidate.Name, name, StringComparison.Ordinal))
            .OrderBy(candidate => candidate.GetIndexParameters().Length == 0 ? 0 : 1)
            .FirstOrDefault();
    }
}
