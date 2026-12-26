using System.Reflection;

namespace TripWise.AI;

/// <summary>Marker used to point at this assembly in scans.</summary>
public static class AiAssembly
{
    public static readonly Assembly Instance = typeof(AiAssembly).Assembly;
}
