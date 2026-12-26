# RAG hattı: içe aktarma, SQL Server vektör araması, kaynak gösteren cevap

## Sorun

Asistanın "Ege Yıldızı'nda 15 saat kala iptal edersem ne kesilir?" gibi sorulara cevabı modelin hafızasından değil,
`docs/policies/` altındaki 11 politika belgesinden vermesi gerekiyor. Üç zor kısım var: aynı sorunun firmaya göre
farklı cevabı olması (yanlış firmanın belgesi cevabı bozar), derlemde olmayan soruda uydurmamak, ve tutarların,
sürelerin, yüzdelerin kelimesi kelimesine aktarılması.

## Hat, uçtan uca

```
docs/policies/*.md
  → PolicyDocumentParser   ön madde (title, company, category, version, effective_date) + ## bölümleri
  → MarkdownChunker        bölüm içinde 1200 karakter / 200 örtüşme; parça bölüm sınırını asla aşmaz
  → bge-m3 (Ollama)        gömülen metin: "{belge başlığı} - {bölüm}\n{içerik}"  → vector(1024)
  → KnowledgeDocuments / KnowledgeChunks (SQL Server 2025)

soru → bge-m3 → VECTOR_DISTANCE('cosine', ...) + firma süzgeci → ilk K parça
     → kapı 1: en iyi benzerlik < eşik  → model çağrılmaz, "bilmiyorum", kaynak listesi boş
     → gemma3:4b, JSON şemasına bağlı çıktı {answerable, answer, sources[]}
     → kapı 2: answerable = false       → "bilmiyorum", kaynak listesi boş
     → cevap + yapısal kaynaklar (dosya, başlık, bölüm)
```

Katmanlar: arayüzler ve saf mantık (ayrıştırma, parçalama, BM25, RRF, eşik) `Application/Features/Knowledge`;
SQL ve dosya sistemi `Infrastructure/Knowledge`; Ollama istemcileri, istem ve cevap servisi `TripWise.AI`. Arama
servisi (`IPolicySearch`) HTTP'den bağımsızdır; asistanın `search_policies` aracı aynı arayüzü çağırır.

### İçe aktarma idempotent

Belge başına bir özet tutulur: `SHA-256(ayar imzası + normalleştirilmiş metin)`. Ayar imzası gömme modelini, parça
boyutunu, örtüşmeyi ve başlık ekleme ayarını içerir. Sonuç:

- Dosya değişmediyse gömme çağrısı yapılmaz (ikinci koşu sıfır gömme).
- Dosya **ya da ayar** değiştiyse o belgenin eski parçaları silinip yenileri yazılır. Ayarı imzaya katmak önemli:
  yoksa model değiştirildiğinde eski modelin vektörleri yeni modelin sorgu vektörüyle karşılaştırılır ve hata vermeden
  anlamsız sonuç döner.
- Klasörden kalkan dosyanın belgesi ve parçaları silinir. Klasör boşsa ya da bulunamazsa hiçbir şey silinmez, hata
  dönülür (yanlış yol verildi diye derlemin tamamını silmemek için).
- Bozuk ön maddeli belge atlanır ve raporda `Failed` olarak görünür; diğerleri işlenir.
- Aynı anda iki içe aktarma çalışmaz (`409 knowledge.ingestion_in_progress`).

Tetikleyiciler: `POST /api/knowledge/ingest` (yalnızca Admin) ve `Knowledge:IngestOnStartup` (varsayılan kapalı;
arka plan servisi, Ollama kapalıysa uyarı yazar ve API açılmaya devam eder).

### Ollama kapalıyken

İstemciler tembel kurulur, açılışta ağa çıkılmaz. Çağrı anındaki bağlantı hatası ve zaman aşımı
`AiUnavailableException`'a, o da `ErrorType.Unavailable` → `503 ProblemDetails` (`knowledge.ai_unavailable`)
yanıtına çevrilir. API'nin geri kalanı etkilenmez.

## Neden SQL Server'ın `vector` türü

| | SQL Server 2025 `vector` | Ayrı vektör veritabanı (Chroma, Qdrant…) |
|---|---|---|
| İşletim | Ek servis yok; yedek, yetki, izleme tek yerde | Ayrı servis, ayrı yedek, ayrı sürüm |
| Tutarlılık | Belge ve parçaları tek transaction'da değişir | İki depo arasında tutarlılığı uygulama sağlar |
| Süzme | Firma süzgeci sıradan bir `JOIN` + `WHERE` | Üstveri süzgeci; ilişkisel veriyle birleştirme uygulamada |
| Ölçek | Tam arama O(n); ANN dizini (DiskANN) önizlemede | HNSW vb. olgun; milyonlarca vektör için tasarlanmış |
| Özellik | Yerleşik hibrit/yeniden sıralama yok | Çoğunda yerleşik hibrit arama, nicemleme |

Bu derlem 11 belge, 100'ün altında parça. Tam arama (`VECTOR_DISTANCE` ile her satırı karşılaştırma) burada hem en
hızlı hem de **kesin** sonuçtur: ANN dizinleri hız için geri çağırmadan (recall) ödün verir ve ancak on binlerce
vektörden sonra anlam kazanır. Yaklaşık aramaya (`VECTOR_SEARCH` + DiskANN dizini) geçiş, arama sınıfının içinde
kalan bir değişikliktir; arayüz aynı kalır. Derlem yüz binlerce parçaya çıkarsa ya da çok kiracılı yoğun yazma
gelirse ayrı bir vektör veritabanı yeniden değerlendirilir.

Sorgu, EF Core `SqlQueryRaw` ile parametreli ham SQL'dir; soru vektörü `SqlVector<float>` parametresi olarak gider,
metin birleştirme yoktur. Firma süzgeci: `d.CompanyId IS NULL OR co.Slug = @company` (platform belgeleri her zaman
dahil).

## Parçalama kararı

- **Sınır `##` bölümüdür.** Belgeler zaten konu başına bir bölüm olarak yazılmış; kaynak gösterimi de bölüm
  düzeyinde. Bölümü aşan parça iki konuyu karıştırır ve kaynağı belirsizleştirir.
- **1200/200.** Bölümlerin hepsi 1200 karaktere sığıyor, yani pratikte bir bölüm = bir parça. Örtüşme yalnızca uzun
  bölümlerde, tam cümle/satır birimleriyle uygulanır (tablo satırı ya da cümle ortadan bölünmez).
- **Başlık öneki.** "İade kesintisi" bölümü 4 firmada aynı adla var ve metinlerde firma adı her zaman geçmiyor.
  Gömülen metne belge başlığı ve bölüm adı eklenir; saklanan ve modele verilen içerik ise özgün metindir.

## Hibrit arama deneyi

İmajda tam metin araması olup olmadığı çalıştırıcıda `FULLTEXTSERVICEPROPERTY('IsFullTextInstalled')` ile denetlenir.
Buna bağlı kalmamak için sözcüksel taraf bellekte BM25 olarak yazıldı (Türkçe için küçük harfe çevirme, kesme
işaretinden sonraki eki atma, aksan katlama, 4 karakterlik kök yaklaşımı) ve vektör sıralamasıyla RRF (k = 60) ile
birleştirildi. Kullanılan imajda tam metin bileşeni kurulu değil (ölçüldü). Sonuç: hibrit, İsabet@1'i %89,5'ten
%81,6'ya düşürdü; `Knowledge:HybridSearch` varsayılan olarak kapalı (ayrıntı "Ölçüm" bölümünde).

## "Bilmiyorum" nasıl sağlanıyor

1. **Benzerlik eşiği** (`Knowledge:MinSimilarity`, ölçümle 0,40): en iyi parçanın kosinüs benzerliği eşiğin altındaysa model hiç
   çağrılmaz. Ucuz ve belirleyicidir; alan dışı soruları ("İstanbul'da hava nasıl") keser.
2. **Model kapısı**: çıktı JSON şemasına bağlıdır ve `answerable` alanı zorunludur. Sistem istemi "cevap kaynaklarda
   yoksa `answerable=false`" der. Eşiğin kesemediği yakın ıskaları ("Poyraz'da öğrenci indirimi": indirim bölümü var
   ama öğrenci yok) bu kapı yakalar.
3. Reddetme metni iki kapıda da sabittir (sorunun diline göre Türkçe/İngilizce; modelin kendi reddetme cümlesi kullanılmaz), kaynak listesi boş döner; model reddederken
   kaynak uyduramaz.

Dil ve sayı kuralları istemin hem başında hem kullanıcı mesajının sonunda yinelenir (küçük modeller uzun bağlamda
baştaki kuralı unutuyor): "cevabı sorunun dilinde ver", "tutar, süre ve yüzdeleri kaynakta yazdığı gibi aktar".
Sıcaklık 0.

## Ölçüm

Çalıştırma ve ölçüt tanımları: [`eval/README-rag.md`](../../eval/README-rag.md). Setler: ortak asistan setinin
`policy` (8) ve `unanswerable` (3) örnekleri + arama için yazılan `eval/retrieval_eval.jsonl` (30 + 8); toplam 38
cevaplanabilir, 11 cevaplanamaz soru. Modeller `bge-m3` ve `gemma3:4b`, SQL Server 2025 (Testcontainers). Ham
raporlar: [`eval/reports/`](../../eval/reports/) (26 Aralık 2026).

### Arama (n = 38)

| Ayar | İsabet@1 | İsabet@3 | MRR | Kapsama@6 |
|---|---|---|---|---|
| Başlıksız gömme, 1200/200, vektör | %84,2 | %92,1 | 0,873 | %90,8 |
| **Başlıklı gömme, 1200/200, vektör (varsayılan)** | **%89,5** | **%100** | **0,943** | **%99,3** |
| Başlıklı gömme, 300/60, vektör | %89,5 | %100 | 0,943 | %99,3 |
| Başlıksız gömme, 300/60, vektör | %81,6 | %92,1 | 0,855 | %89,5 |
| Başlıklı gömme, 1200/200, hibrit (BM25 + RRF) | %81,6 | %97,4 | 0,890 | %96,1 |
| Başlıklı gömme, vektör, firma süzgeci kapalı | %89,5 | %100 | 0,943 | %99,3 |

Okuması:

- **Başlık öneki en büyük kazanç:** İsabet@1 +5,3 puan, İsabet@3 %92 → %100. Tutuldu.
- **Parça boyutu fark etmiyor:** bölümler kısa olduğu için 300/60 yalnızca 6 parça fazla üretiyor (57 → 63) ve
  sonuç aynı. Daha az parça ve bölüm = parça sadeliği için 1200/200 kaldı.
- **Hibrit kötüleştirdi:** İsabet@1 %89,5 → %81,6. Kısa, günlük dille yazılmış sorularda BM25 yanlış bölümü öne
  çekiyor ve eşit ağırlıklı RRF vektörün doğru birincisini yerinden ediyor. Varsayılan yalnızca vektör; kod ayar
  arkasında duruyor. (RagLLM aynı sorunu ağırlıklı RRF ile çözmüştü; burada 57 parçada buna gerek görülmedi.)
- **Firma süzgeci sıralamayı değiştirmedi** (başlık öneki firma adını zaten taşıyor); süzgeç yine de açık, çünkü
  yanlış firmanın parçasının modele hiç gitmemesi doğruluk güvencesi.
- İlk sırada bulunamayan 4 sorunun hepsi ilk 3'te; biri yazım hatalı ve Türkçe karaktersiz
  ("poyraz la kedimi goturcem kac para").

### Benzerlik eşiği

| | n | En düşük | Ortanca | En yüksek |
|---|---|---|---|---|
| Cevaplanabilir | 38 | 0,458 | 0,686 | 0,777 |
| Cevaplanamaz | 11 | 0,342 | 0,582 | 0,634 |

| Eşik | Doğru reddetme (n = 11) | Yanlış reddetme (n = 38) |
|---|---|---|
| **0,40 (seçilen)** | 1 | 0 |
| 0,50 (ilk değer) | 3 | 2 |
| 0,60 | 9 | 4 |
| 0,64 | 11 | 9 |

İki dağılım iç içe: yakın ıskalar ("Poyraz'da öğrenci indirimi", 0,58) birçok gerçek sorudan daha yüksek benzerlik
alıyor. Eşik tek başına ayırıcı değil; yanlış reddetme üretmeyen en yüksek değer olan **0,40** seçildi. Görevi alan
dışı soruları model çağırmadan kesmek (hava durumu: 0,34); yakın ıskalar modelin `answerable` kararına kalıyor.

### Cevap üretme (`gemma3:4b`, sıcaklık 0)

| Koşu | Olgu aktarma | Tüm olguları geçen örnek | Yanlış reddetme (n = 38) | Doğru reddetme (n = 11) |
|---|---|---|---|---|
| 1. İlk istem, eşik 0,50 | 35/43 (%81,4) | 24/32 | 6 (2 eşik, 4 model) | 11/11 (3 eşik, 8 model) |
| **2. Eşik 0,40 + istem düzeltmeleri (seçilen)** | **38/43 (%88,4)** | **27/32** | **4 (hepsi model)** | **11/11 (1 eşik, 10 model)** |
| 3. Şemada önce `answer`, sonra `answerable` | 35/43 (%81,4) | 24/32 | 1 | 5/11 |

- Koşu 2'deki istem düzeltmeleri: "kaynak bir şeyin yapılamadığını yazıyorsa bu da cevaptır", "aralıklı kuralda
  önce değerin hangi aralığa düştüğünü belirle", "cevap metnine kaynak numarası yazma". Ayrıca model reddettiğinde
  kendi cümlesi yerine sabit metin dönüyor (koşu 1'de `"answerable"` gibi anlamsız reddetme metinleri görüldü).
- Koşu 3 öğretici bir başarısızlık: karar alanını cevabın arkasına almak yanlış reddetmeyi 4'ten 1'e indirdi ama
  model önce bir cevap uydurup sonra onu onayladı ("Hayır, otobüslerde hamile yolcu taşınmaz"). Uydurma, yanlış
  reddetmeden çok daha pahalı olduğu için geri alındı.
- Eşik kapalıyken de 11/11 reddediliyor; eşiğin katkısı doğruluk değil maliyet (alan dışı soruda model çağrısı yok).

### Gecikme (koşu 2, sıralı tek istek, modeller sıcak)

| Adım | n | p50 | p95 | En yüksek |
|---|---|---|---|---|
| Soru gömme (`bge-m3`) | 49 | 13 ms | 20 ms | 24 ms |
| Vektör araması (SQL Server, 57 parça) | 49 | 1 ms | 2 ms | 2 ms |
| Cevap üretme (`gemma3:4b`) | 48 | 878 ms | 1413 ms | 3453 ms |
| Uçtan uca | 48 | 880 ms | 1415 ms | 3475 ms |

İçe aktarma: 11 belge, 57 parça, gömme toplam 2,9-3,2 sn; ikinci koşuda 0 gömme. Soğuk başlangıç ayrı: Ollama
yeniden başladıktan sonraki ilk cevap 7,2 sn sürdü (modelin belleğe yüklenmesi dahil).

### Ölçümün gösterdiği sınırlar

- **Olgu ölçütü iyimser.** `must_include` alt dize araması, içinde doğru sayı geçen ama kendisiyle çelişen cevabı
  geçirir. Örnek (koşu 2, policy-02): cevap "%30 kesinti"yi içeriyor ama "15 saat önce iptal mümkün değildir" diye
  başlıyor. Gerçek kalite için hakemli ölçüm gerekir (asistan değerlendirmesinin işi).
- **Küçük modelin sayı karşılaştırma hataları.** Kalan hatalar aramadan değil üretimden: doğru bölüm bağlamda
  olduğu hâlde model iki firmanın sayılarını karıştırıyor (policy-06, ret-24) ya da çok parçalı kuralın bir kısmını
  atlıyor (policy-05, policy-08). Arama %100 İsabet@3 verirken cevap %88'de kalıyor; darboğaz `gemma3:4b`.
- **Kalan 4 yanlış reddetme** "asistan benim yerime ödeme yapabilir mi" türü, cevabı "hayır" olan sorular.
- Değerlendirme seti küçük (49 soru) ve soruları sistemi yazan kişi yazdı; yüzdeler bir yön gösterir, kesinlik değil.

## Çatı durumu: Semantic Kernel ve Microsoft Agent Framework

Görev tanımı Semantic Kernel'i öneriyordu; pakete başvurmadan önce güncel durumuna bakıldı (Aralık 2026):

- **Semantic Kernel bakım modunda.** Paketler yayımlanmaya devam ediyor (1.83.0) ama yalnızca kritik düzeltme
  alıyor; yeni özellik geliştirmesi durdu.
- **Ardılı Microsoft Agent Framework** (`Microsoft.Agents.AI`, 1.0 sürümü Nisan 2026, bu not yazılırken 1.29.0).
  Semantic Kernel ile AutoGen'i birleştiriyor; Microsoft yeni projeler için bunu öneriyor ve bir geçiş kılavuzu
  yayımlıyor.
- **İkisi de `Microsoft.Extensions.AI` soyutlamalarının üzerinde.** Agent Framework ajanı doğrudan bir `IChatClient`
  alır; Semantic Kernel'in kendi gömme arayüzü (`ITextEmbeddingGenerationService`) kullanımdan kaldırılıp
  `IEmbeddingGenerator` ile değiştirildi.

Sonuç: RAG hattı iki çatıya da başvurmuyor, yalnızca `IChatClient` ve `IEmbeddingGenerator` kullanıyor. Asistan
(araç çağrısı, yönlendirme) Agent Framework ile yazılacak ve bu dalın DI'a kaydettiği `IChatClient`'ı olduğu gibi
alacak; çatı değişse bile RAG tarafına dokunulmaz.

Kaynaklar:
[Semantic Kernel and Microsoft Agent Framework](https://devblogs.microsoft.com/semantic-kernel/semantic-kernel-and-microsoft-agent-framework/),
[Agent Framework 1.0 duyurusu](https://visualstudiomagazine.com/articles/2026/04/06/microsoft-ships-production-ready-agent-framework-1-0-for-net-and-python.aspx),
[gömme arayüzü geçiş kılavuzu](https://learn.microsoft.com/en-us/semantic-kernel/support/migration/text-embedding-obsolete-migration-guide).

## Python RagLLM'den farkları

Ortak olanlar: aynı Ollama sunucusu ve modeller (`bge-m3`, `gemma3:4b`), 1200/200 parça boyutu, gömülen metne
başlık bağlamı ekleme fikri, RRF, numaralı kaynaklarla istem, sorunun dilinde cevap kuralı.

| | RagLLM (Python, FastAPI) | TripWise (.NET) |
|---|---|---|
| Amaç | Genel belge sohbeti: PDF/DOCX/OCR, URL, koleksiyonlar | Tek alan: 11 Markdown politika belgesi, asistanın bir aracı |
| Vektör deposu | PostgreSQL + pgvector, HNSW dizini (yaklaşık); isteğe bağlı Qdrant | SQL Server 2025 `vector(1024)`, dizinsiz tam (kesin) arama |
| Sözcüksel taraf | PostgreSQL tam metin (`tsvector`, `ts_rank_cd`) | Bellekte BM25 (derlem küçük; tam metin bileşenine bağımlılık yok) |
| Birleştirme | Ağırlıklı RRF (`rrf_k=2`, vektör 1,0 / kelime 0,3), varsayılan hibrit | Eşit ağırlıklı RRF (k = 60), varsayılan yalnızca vektör |
| Ek aşamalar | Sorgu yeniden yazma, çoklu sorgu/HyDE, cross-encoder reranker | Yok; hat göm → ara → üret |
| Parçalama | Dört strateji (recursive, markdown, sentence, semantic), yüklemede seçilir | Tek strateji: önce `##` bölümü, sonra boyut; ön maddeden firma/kategori |
| Süzme | Koleksiyon / belge kimlikleri | Firma tablosuna `JOIN`; platform belgeleri her zaman dahil |
| Reddetme | İstem kuralı + cevap sonrası kaynak ve sayı denetimi | Model çağrılmadan benzerlik eşiği + şemaya bağlı `answerable` alanı |
| Kaynaklar | Metin içinde `[n]`, sonradan ayıklanır | JSON şemasında `sources` dizisi → dosya, başlık, bölüm |
| Çıktı | NDJSON akışı, sohbet geçmişi, izler tablosu | Tek JSON yanıt; sohbet ve araç çağrısı `ai-assistant` işi |
| İstemci | Elle yazılmış `httpx` Ollama istemcisi | `Microsoft.Extensions.AI` soyutlamaları (`IChatClient`, `IEmbeddingGenerator`) + OllamaSharp |
| Hata | HTTP istisnaları | `Result` → `ProblemDetails`; Ollama kapalıyken 503 |
| İçe aktarma | Yükleme başına; aynı içerik özeti kopya sayılır | Klasör eşitleme: değişmeyen atlanır, değişen yenilenir, kalkan silinir |

Bilerek alınmayanlar: reranker ve sorgu genişletme (100'den az parçada ek gecikme ve VRAM karşılığını vermez),
HNSW (tam arama zaten milisaniyeler), çoklu parçalama stratejisi (belgelerin biçimi tek ve bizim elimizde).

## Mülakatta sorulabilecekler

- **Neden RAG tarafında bir orkestrasyon çatısı yok?** Hat üç çağrıdan ibaret: göm, ara, üret. Semantic
  Kernel bakım modunda, ardılı Microsoft Agent Framework; ikisi de `Microsoft.Extensions.AI` soyutlamalarının üzerine
  kurulu. RAG tarafı yalnızca bu soyutlamalara bağlı, dolayısıyla sağlayıcı (Ollama → Azure OpenAI) DI kaydında
  değişir.
- **Eşik neden tek başına yetmez?** Yakın ıskalarda konu aynı olduğu için benzerlik yüksektir; cevabın metinde olup
  olmadığını yalnızca metni okuyan model söyleyebilir.
- **Model değişirse?** Ayar imzası değiştiği için bir sonraki içe aktarma tüm belgeleri yeniden gömer; `vector(1024)`
  sütun boyutu farklı boyutlu bir model için migration ister.
- **Testlerde model yok mu?** Tümleştirme testleri belirlenimci bir sahte gömücü (özetlenmiş kelime torbası) ve sahte
  sohbet istemcisiyle gerçek SQL Server üzerinde çalışır; gerçek Ollama testleri ayrı kategoridedir
  (`TRIPWISE_OLLAMA_TESTS=1`).
