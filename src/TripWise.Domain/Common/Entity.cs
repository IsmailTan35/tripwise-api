namespace TripWise.Domain.Common;

/// <summary>
/// Tüm varlıkların ortak tabanı. Kimlik, nesne oluşturulurken üretilir (zamana göre sıralı UUID v7);
/// böylece varlık veritabanına yazılmadan önce de başka varlıklar tarafından gösterilebilir.
/// </summary>
public abstract class Entity
{
    public Guid Id { get; protected set; } = Guid.CreateVersion7();
}
