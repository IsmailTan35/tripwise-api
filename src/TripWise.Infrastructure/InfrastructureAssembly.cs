using System.Reflection;

namespace TripWise.Infrastructure;

/// <summary>Marker used to refer to this assembly in scans.</summary>
public static class InfrastructureAssembly
{
    public static readonly Assembly Instance = typeof(InfrastructureAssembly).Assembly;
}
