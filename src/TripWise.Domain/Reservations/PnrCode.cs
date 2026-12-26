using System.Security.Cryptography;

namespace TripWise.Domain.Reservations;

/// <summary>PNR: yolcunun rezervasyonunu sorguladığı 6 karakterlik kod.</summary>
public static class PnrCode
{
    public const int Length = 6;

    // Karıştırılan karakterler (0/O, 1/I) alfabede yok.
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static string Generate() => RandomNumberGenerator.GetString(Alphabet, Length);
}
