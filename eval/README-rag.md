# RAG değerlendirmesi

Politika belgeleri üzerindeki arama ve cevap üretme hattını ölçer. Asistanın tamamını (araç seçimi, yönlendirme,
guardrail) ölçen çalıştırıcı ayrıdır; set tanımları için [README.md](README.md).

## Setler

| Dosya | Kullanılan örnekler | Not |
|---|---|---|
| `assistant_eval.jsonl` | `policy` (8) + `unanswerable` (3) | Ortak asistan seti; bu çalıştırıcı yalnızca RAG kategorilerini okur |
| `retrieval_eval.jsonl` | `policy` (30) + `unanswerable` (8) | Yalnızca arama için yazıldı; aynı alanlar + `tags` |

`retrieval_eval.jsonl` etiketleri: `paraphrase` (belgedeki kelimeler kullanılmadan sorulan), `company_contrast` (aynı
soru, firmaya göre farklı cevap), `colloquial` (günlük dil), `typo` (yazım hatalı, Türkçe karaktersiz), `multi_doc`,
`english`; cevaplanamazlarda `missing_topic`, `near_miss` (çok benzer bir bölüm var ama cevap yok), `out_of_domain`.
Firma süzgeci, örnekteki beklenen `search_policies` çağrısının `company` parametresinden alınır.

Her beklenen kaynağın (dosya + `##` başlığı) derlemde gerçekten var olduğunu bir birim testi denetler
(`PolicyDocumentParserTests.Expected_sources_of_the_eval_sets_exist_in_the_corpus`).

## Çalıştırma

Gerekenler: çalışan Docker (Testcontainers geçici bir SQL Server 2025 başlatır; compose yığınındaki veritabanına
dokunulmaz) ve `bge-m3` ile `gemma3:4b` yüklü bir Ollama (`OLLAMA_BASE_URL`, varsayılan `http://localhost:11434`).

```powershell
dotnet run --project eval/TripWise.Eval
```

Yalnızca arama ve eşik (sohbet modeli çağrılmaz, yaklaşık bir dakika):

```powershell
dotnet run --project eval/TripWise.Eval -- --skip-answers
```

Cevap ölçümünde başka bir eşik denemek için:

```powershell
dotnet run --project eval/TripWise.Eval -- --min-similarity 0.55
```

Rapor `eval/reports/rag-eval-<tarih>-<saat>.md` olarak yazılır.

## Ölçülenler

| Ölçüt | Tanım |
|---|---|
| İsabet@1, İsabet@3 | İlk K sonuçta beklenen (dosya, bölüm) çiftlerinden en az biri var |
| MRR | İlk doğru sonucun sırasının tersi, örneklerin ortalaması |
| Kapsama@6 | Beklenen kaynakların ilk 6 sonuçta bulunan oranı (birden çok belge isteyen sorular için) |
| Doğru / yanlış reddetme | Benzerlik eşiğinin cevaplanamaz soruları reddetme ve cevaplanabilirleri yanlışlıkla reddetme oranı |
| Olgu aktarma | `must_include` ifadelerinin cevapta geçme oranı ([README.md](README.md) içindeki normalleştirmeyle) |
| Kaynak isabeti / kesinliği | Cevabın gösterdiği kaynakların beklenenlerle örtüşmesi |
| Gecikme | Soru gömme, vektör araması, cevap üretme: p50, p95 |

Karşılaştırılan ayarlar `eval/TripWise.Eval/Program.cs` içindeki `configs` listesindedir: gömülen metne başlık ekleme
açık/kapalı, parça boyutu 1200/200 ve 300/60, hibrit açık/kapalı, firma süzgeci açık/kapalı. Cevap ölçümü LLM hakem
kullanmaz; yalnızca metin denetimidir (hakemli ölçüm asistan değerlendirmesinin işidir).

## Gerçek Ollama gerektiren testler

Varsayılan `dotnet test` koşusunda atlanır. Açmak için:

```powershell
$env:TRIPWISE_OLLAMA_TESTS = "1"; dotnet test --project tests/TripWise.IntegrationTests
```

Bu testlerden biri üç örnek soruyu `POST /api/knowledge/ask` uç noktasına sorar ve yanıtları
`eval/reports/ask-endpoint-samples.md` dosyasına yazar.
