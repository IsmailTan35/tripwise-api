namespace TripWise.IntegrationTests.Infrastructure;

/// <summary>
/// All integration test classes are in this collection: the containers and the application start once, the classes run
/// sequentially (not in parallel, because they share the same database). On a new test class, add
/// <c>[Collection(IntegrationTestGroup.Name)]</c> and take <see cref="TripWiseApiFactory"/> from the constructor.
/// </summary>
[CollectionDefinition(Name)]
public sealed class IntegrationTestGroup : ICollectionFixture<TripWiseApiFactory>
{
    public const string Name = "integration";
}
