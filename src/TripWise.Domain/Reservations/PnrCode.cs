using System.Security.Cryptography;

namespace TripWise.Domain.Reservations;

/// <summary>PNR: the 6-character code the passenger uses to look up a reservation.</summary>
public static class PnrCode
{
    public const int Length = 6;

    // Easily confused characters (0/O, 1/I) are not in the alphabet.
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static string Generate() => RandomNumberGenerator.GetString(Alphabet, Length);
}
