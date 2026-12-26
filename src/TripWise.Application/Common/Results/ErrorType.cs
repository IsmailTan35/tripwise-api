namespace TripWise.Application.Common.Results;

/// <summary>Hatanın türü; API katmanı bunu HTTP durum koduna çevirir.</summary>
public enum ErrorType
{
    /// <summary>Beklenmeyen hata → 500.</summary>
    Failure = 0,

    /// <summary>Girdi doğrulaması başarısız → 400.</summary>
    Validation = 1,

    /// <summary>Kimlik doğrulanamadı → 401.</summary>
    Unauthorized = 2,

    /// <summary>Kimlik belli ama yetki yok → 403.</summary>
    Forbidden = 3,

    /// <summary>Kayıt yok → 404.</summary>
    NotFound = 4,

    /// <summary>Kaynağın şu anki durumuyla çakışma (ör. koltuk başkasında, eşzamanlı güncelleme) → 409.</summary>
    Conflict = 5,

    /// <summary>İstek biçimce doğru ama bir iş kuralını çiğniyor → 422.</summary>
    BusinessRule = 6,

    /// <summary>Bağımlı bir servis (ör. model sunucusu) şu an yanıt vermiyor → 503.</summary>
    Unavailable = 7,

    /// <summary>Ödeme alınamadı (kart reddedildi) → 402.</summary>
    PaymentRequired = 8,
}
