using System.Reflection;

namespace TripWise.Infrastructure;

/// <summary>Bu derlemeyi taramalarda göstermek için kullanılan işaretçi.</summary>
public static class InfrastructureAssembly
{
    public static readonly Assembly Instance = typeof(InfrastructureAssembly).Assembly;
}
