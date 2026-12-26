using System.Reflection;

namespace TripWise.AI;

/// <summary>Bu derlemeyi taramalarda göstermek için kullanılan işaretçi.</summary>
public static class AiAssembly
{
    public static readonly Assembly Instance = typeof(AiAssembly).Assembly;
}
