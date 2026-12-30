namespace Wcl.Runtime;

/// <summary>Immutable, backend-neutral render transform description.</summary>
public abstract record WclTransform;

/// <summary>Moves rendered content without changing its layout slot.</summary>
public sealed record WclTranslateTransform(double X, double Y) : WclTransform;

/// <summary>Scales rendered content around its transform origin.</summary>
public sealed record WclScaleTransform(double ScaleX, double ScaleY) : WclTransform;

/// <summary>Rotates rendered content in degrees around its transform origin.</summary>
public sealed record WclRotateTransform(double Angle) : WclTransform;

/// <summary>Composes child transforms in declaration order.</summary>
public sealed record WclTransformGroup(IReadOnlyList<WclTransform> Children) : WclTransform;

/// <summary>Normalized transform origin, where (0,0) is top-left and (1,1) bottom-right.</summary>
public readonly record struct WclPoint(double X, double Y);
