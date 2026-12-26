using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;
using TripWise.Application.Features.Reservations;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Reservations;

/// <summary>Redis kilidinin kendi davranışı (gerçek Redis'e karşı): hep-ya-hiç alma ve sahibini bilen bırakma.</summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class RedisSeatHoldLockTests(TripWiseApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ISeatHoldLock Lock => factory.Services.GetRequiredService<ISeatHoldLock>();

    private IDatabase Redis => factory.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();

    private static string Key(Guid tripId, int seat) => $"tripwise:seat-lock:{{{tripId:N}}}:{seat}";

    [Fact]
    public async Task Second_acquire_is_busy_until_the_first_lease_is_released()
    {
        var tripId = Guid.NewGuid();

        var first = await Lock.TryAcquireAsync(tripId, [4], Ct);
        var second = await Lock.TryAcquireAsync(tripId, [4], Ct);

        Assert.Equal(SeatLockStatus.Acquired, first.Status);
        Assert.Equal(SeatLockStatus.Busy, second.Status);

        // Anahtarın süresi vardır: kilidi alan süreç ölürse kilit sonsuza kadar kalmaz.
        var ttl = await Redis.KeyTimeToLiveAsync(Key(tripId, 4));
        Assert.InRange(ttl!.Value, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(15));

        await first.DisposeAsync();

        await using var third = await Lock.TryAcquireAsync(tripId, [4], Ct);
        Assert.Equal(SeatLockStatus.Acquired, third.Status);
    }

    [Fact]
    public async Task Overlapping_set_is_rejected_as_a_whole_and_leaves_no_partial_lock()
    {
        var tripId = Guid.NewGuid();

        await using var held = await Lock.TryAcquireAsync(tripId, [2, 3], Ct);
        var overlapping = await Lock.TryAcquireAsync(tripId, [1, 2, 5], Ct);

        Assert.Equal(SeatLockStatus.Busy, overlapping.Status);

        // 2 doluydu; 1 ve 5 boş olduğu hâlde kilitlenmedi.
        Assert.False(await Redis.KeyExistsAsync(Key(tripId, 1)));
        Assert.False(await Redis.KeyExistsAsync(Key(tripId, 5)));

        // Aynı seferin çakışmayan koltukları ve başka seferin aynı numaralı koltukları etkilenmez.
        await using var disjoint = await Lock.TryAcquireAsync(tripId, [1, 5], Ct);
        await using var otherTrip = await Lock.TryAcquireAsync(Guid.NewGuid(), [2, 3], Ct);

        Assert.Equal(SeatLockStatus.Acquired, disjoint.Status);
        Assert.Equal(SeatLockStatus.Acquired, otherTrip.Status);
    }

    [Fact]
    public async Task Release_does_not_delete_a_lock_that_now_belongs_to_someone_else()
    {
        var tripId = Guid.NewGuid();
        var lease = await Lock.TryAcquireAsync(tripId, [9], Ct);

        // Kilidimizin süresi doldu ve anahtar başkasına geçti (başkasının jetonu yazılı).
        await Redis.StringSetAsync(Key(tripId, 9), "baskasinin-jetonu", TimeSpan.FromSeconds(30));

        await lease.DisposeAsync();

        // Düz DEL kullanılsaydı başkasının kilidi silinirdi; jeton karşılaştırması bunu engeller.
        Assert.Equal("baskasinin-jetonu", (string?)await Redis.StringGetAsync(Key(tripId, 9)));

        await Redis.KeyDeleteAsync(Key(tripId, 9));
    }
}
