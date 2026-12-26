using System.Reflection;

namespace TripWise.Application;

/// <summary>Bu derlemeyi taramalarda (installer, doğrulayıcı) göstermek için kullanılan işaretçi.</summary>
public static class ApplicationAssembly
{
    public static readonly Assembly Instance = typeof(ApplicationAssembly).Assembly;
}
