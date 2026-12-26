namespace TripWise.Domain.Common;

/// <summary>
/// Common base of all entities. The id is generated when the object is created (time-ordered UUID v7);
/// this way the entity can be referenced by other entities even before it is written to the database.
/// </summary>
public abstract class Entity
{
    public Guid Id { get; protected set; } = Guid.CreateVersion7();
}
