# `POST /api/knowledge/ask` örnek yanıtları

Gerçek Ollama (`bge-m3` + `gemma3:4b`) ve gerçek SQL Server ile, `OllamaLiveTests` tarafından üretildi.

## Firma farkı

İstek:

```json
{
  "question": "Ege Yıldızı biletimi otobüs kalkmadan 15 saat önce iptal etsem param ne olur",
  "company": "ege-yildizi"
}
```

Yanıt:

```json
{
  "answer": "Ege Yıldızı'nda biletin otobüs kalkmadan 15 saat önce iptal edilmesi mümkün değildir. Kaynak’e göre, iptal süresi kalkışa 6 saatten az kalırsa iade yapılmaz. Bu durumda, biletin iptali durumunda kesinti uygulanır. Kesinti oranı kalkışa kalan süreye bağlıdır: Kalkışa 24 saat veya daha fazla varsa %10 kesinti, 24 saatten az, 6 saat veya daha fazla varsa %30 kesinti.",
  "answered": true,
  "sources": [
    {
      "fileName": "ege-yildizi-iade-iptal.md",
      "documentTitle": "Ege Yıldızı İade ve İptal Kuralları",
      "section": "İptal süreleri ve kesinti oranları",
      "company": "ege-yildizi"
    }
  ],
  "diagnostics": {
    "bestSimilarity": 0.7364888191223145,
    "retrievedChunks": 6,
    "model": "gemma3:4b",
    "embeddingMs": 15,
    "searchMs": 2,
    "generationMs": 4110,
    "refusedBy": null
  }
}
```

## İki belgeyi birleştiren

İstek:

```json
{
  "question": "Asistana Bozkır'dan koltuk ayırttırırsam ne kadar süre tutuluyor? Bir de ödedikten sonra kalkışa 10 saat kala vazgeçersem ne kesilir?",
  "company": null
}
```

Yanıt:

```json
{
  "answer": "Bozkır Ekspres'ten koltuk ayırttıktan sonra, taslak rezervasyon 10 dakika boyunca sizin adınıza tutulur. Bu süre içinde onay ve ödeme tamamlanmalıdır. Kalkışa 10 saat kala vazgeçerseniz, iptal süresine göre %15 kesinti uygulanır.",
  "answered": true,
  "sources": [
    {
      "fileName": "tripwise-odeme-rezervasyon.md",
      "documentTitle": "TripWise Ödeme ve Rezervasyon Kuralları",
      "section": "Taslak rezervasyon ve koltuk tutma süresi",
      "company": "tripwise"
    }
  ],
  "diagnostics": {
    "bestSimilarity": 0.6404477953910828,
    "retrievedChunks": 6,
    "model": "gemma3:4b",
    "embeddingMs": 16,
    "searchMs": 2,
    "generationMs": 1880,
    "refusedBy": null
  }
}
```

## Derlemde olmayan

İstek:

```json
{
  "question": "Poyraz'da öğrenci indirimi var mı, yüzde kaç?",
  "company": "poyraz"
}
```

Yanıt:

```json
{
  "answer": "Bu konuda elimdeki belgelerde bilgi yok, bu yüzden cevap veremiyorum. İlgili firmayla iletişime geçmenizi öneririm.",
  "answered": false,
  "sources": [],
  "diagnostics": {
    "bestSimilarity": 0.581760048866272,
    "retrievedChunks": 6,
    "model": "gemma3:4b",
    "embeddingMs": 11,
    "searchMs": 2,
    "generationMs": 1365,
    "refusedBy": "model"
  }
}
```
