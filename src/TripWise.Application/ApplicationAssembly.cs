using System.Reflection;

namespace TripWise.Application;

/// <summary>Marker used to point at this assembly in scans (installers, validators).</summary>
public static class ApplicationAssembly
{
    public static readonly Assembly Instance = typeof(ApplicationAssembly).Assembly;
}
