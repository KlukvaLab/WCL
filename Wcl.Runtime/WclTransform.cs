namespace Wcl.Runtime;

/// <summary>Immutable, backend-neutral render transform description.</summary>
public abstract record WclTransform;

/// <summary>Moves rendered content without changing its layout slot.</summary>
public sealed record WclTranslateTransform : WclTransform
{
    public WclTranslateTransform(double x, double y)
    {
        WclTransformValidation.RequireFinite(x, nameof(x));
        WclTransformValidation.RequireFinite(y, nameof(y));
        X = x;
        Y = y;
    }

    public double X { get; }
    public double Y { get; }
}

/// <summary>Scales rendered content around its transform origin.</summary>
public sealed record WclScaleTransform : WclTransform
{
    public WclScaleTransform(double scaleX, double scaleY)
    {
        WclTransformValidation.RequireFinite(scaleX, nameof(scaleX));
        WclTransformValidation.RequireFinite(scaleY, nameof(scaleY));
        ScaleX = scaleX;
        ScaleY = scaleY;
    }

    public double ScaleX { get; }
    public double ScaleY { get; }
}

/// <summary>Rotates rendered content in degrees around its transform origin.</summary>
public sealed record WclRotateTransform : WclTransform
{
    public WclRotateTransform(double angle)
    {
        WclTransformValidation.RequireFinite(angle, nameof(angle));
        Angle = angle;
    }

    public double Angle { get; }
}

/// <summary>Composes child transforms in declaration order using an immutable snapshot.</summary>
public sealed record WclTransformGroup : WclTransform
{
    public const int MaximumDepth = 32;

    public WclTransformGroup(IEnumerable<WclTransform> children)
    {
        ArgumentNullException.ThrowIfNull(children);
        var snapshot = children.ToArray();
        if (snapshot.Length == 0)
            throw new ArgumentException("A transform group must contain at least one transform.", nameof(children));
        if (snapshot.Any(child => child is null))
            throw new ArgumentException("A transform group cannot contain null children.", nameof(children));
        WclTransformValidation.ValidateDepth(thisDepth: 0, snapshot);
        Children = Array.AsReadOnly(snapshot);
    }

    public IReadOnlyList<WclTransform> Children { get; }
}

/// <summary>Normalized transform origin, where (0,0) is top-left and (1,1) bottom-right.</summary>
public readonly record struct WclPoint(double X, double Y);

internal static class WclTransformValidation
{
    public static void RequireFinite(double value, string parameterName)
    {
        if (!double.IsFinite(value))
            throw new ArgumentOutOfRangeException(parameterName, "Transform values must be finite numbers.");
    }

    public static bool IsFinite(WclPoint point) => double.IsFinite(point.X) && double.IsFinite(point.Y);

    public static bool IsSupported(WclTransform? transform) => transform switch
    {
        null => true,
        WclTranslateTransform or WclScaleTransform or WclRotateTransform => true,
        WclTransformGroup group => group.Children.All(IsSupported),
        _ => false
    };

    public static void ValidateDepth(int thisDepth, IReadOnlyList<WclTransform> children)
    {
        foreach (var child in children)
        {
            if (child is WclTransformGroup group)
            {
                var childDepth = thisDepth + 1;
                if (childDepth > WclTransformGroup.MaximumDepth)
                    throw new ArgumentException($"Transform group nesting cannot exceed {WclTransformGroup.MaximumDepth} levels.", nameof(children));
                ValidateDepth(childDepth, group.Children);
            }
        }
    }
}
