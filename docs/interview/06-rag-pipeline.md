# RAG pipeline: ingestion, SQL Server vector search, answers that cite their sources

## The problem

The assistant has to answer questions such as "Ege Yıldızı'nda 15 saat kala iptal edersem ne kesilir?" ("What is
deducted if I cancel with Ege Yıldızı 15 hours before departure?") not from the model's memory but from the 11
policy documents under `docs/policies/`. The corpus and the user questions are Turkish by design. There are three
hard parts: the same question has a different answer per company (the wrong company's document ruins the answer),
not making things up for a question that is not in the corpus, and relaying amounts, durations and percentages word
for word.

## The pipeline, end to end

```
docs/policies/*.md
  → PolicyDocumentParser   front matter (title, company, category, version, effective_date) + ## sections
  → MarkdownChunker        1200 characters / 200 overlap within a section; a chunk never crosses a section boundary
  → bge-m3 (Ollama)        embedded text: "{document title} - {section}\n{content}"  → vector(1024)
  → KnowledgeDocuments / KnowledgeChunks (SQL Server 2025)

question → bge-m3 → VECTOR_DISTANCE('cosine', ...) + company filter → top K chunks
     → gate 1: best similarity < threshold  → the model is not called, "I don't know", empty source list
     → gemma3:4b, output bound to a JSON schema {answerable, answer, sources[]}
     → gate 2: answerable = false           → "I don't know", empty source list
     → answer + structured sources (file, title, section)
```

Layers: the interfaces and the pure logic (parsing, chunking, BM25, RRF, threshold) are in
`Application/Features/Knowledge`; SQL and the file system are in `Infrastructure/Knowledge`; the Ollama clients, the
prompt and the answer service are in `TripWise.AI`. The search service (`IPolicySearch`) is independent of HTTP; the
assistant's `search_policies` tool calls the same interface.

### Ingestion is idempotent

One hash is kept per document: `SHA-256(settings signature + normalized text)`. The settings signature contains the
embedding model, the chunk size, the overlap and the heading-prefix setting. The result:

- If the file has not changed, no embedding call is made (a second run does zero embeddings).
- If the file **or the settings** changed, that document's old chunks are deleted and new ones are written.
  Including the settings in the signature matters: without it, when the model is changed the old model's vectors are
  compared with the new model's query vector, and meaningless results come back without any error.
- The document and chunks of a file removed from the folder are deleted. If the folder is empty or cannot be found,
  nothing is deleted and an error is returned (so that the whole corpus is not wiped because a wrong path was given).
- A document with broken front matter is skipped and shows up as `Failed` in the report; the others are processed.
- Two ingestions do not run at the same time (`409 knowledge.ingestion_in_progress`).

Triggers: `POST /api/knowledge/ingest` (Admin only) and `Knowledge:IngestOnStartup` (off by default; a background
service that logs a warning if Ollama is down while the API carries on starting).

### When Ollama is down

The clients are created lazily; nothing goes out to the network at startup. A connection error or timeout at call
time is turned into `AiUnavailableException`, and that into `ErrorType.Unavailable` → a `503 ProblemDetails`
(`knowledge.ai_unavailable`) response. The rest of the API is not affected.

## Why SQL Server's `vector` type

| | SQL Server 2025 `vector` | Separate vector database (Chroma, Qdrant…) |
|---|---|---|
| Operations | No extra service; backup, permissions, monitoring in one place | Separate service, separate backup, separate version |
| Consistency | A document and its chunks change in one transaction | The application keeps the two stores consistent |
| Filtering | The company filter is an ordinary `JOIN` + `WHERE` | Metadata filter; joining with relational data happens in the application |
| Scale | Exact search is O(n); the ANN index (DiskANN) is in preview | HNSW etc. are mature; designed for millions of vectors |
| Features | No built-in hybrid search or reranking | Most have built-in hybrid search and quantization |

This corpus is 11 documents and fewer than 100 chunks. Exact search (comparing every row with `VECTOR_DISTANCE`) is
both the fastest and the **exact** result here: ANN indexes trade recall for speed and only start to make sense
after tens of thousands of vectors. Moving to approximate search (`VECTOR_SEARCH` + a DiskANN index) is a change
that stays inside the search class; the interface stays the same. If the corpus grows to hundreds of thousands of
chunks, or heavy multi-tenant writes arrive, a separate vector database is reconsidered.

The query is parameterized raw SQL through EF Core `SqlQueryRaw`; the question vector goes as a `SqlVector<float>`
parameter and there is no string concatenation. The company filter:
`@company IS NULL OR d.CompanyId IS NULL OR co.Slug = @company` (platform documents are always included).

## The chunking decision

- **The boundary is the `##` section.** The documents are already written as one section per topic, and source
  citation is at section level too. A chunk that crosses a section mixes two topics and blurs the source.
- **1200/200.** Every section fits in 1200 characters, so in practice one section = one chunk. Overlap is applied
  only in long sections, in whole sentence/line units (a table row or a sentence is never split in the middle).
- **Heading prefix.** The "İade kesintisi" ("Refund deduction") section exists under the same name for 4 companies,
  and the company name does not always appear in the text. The document title and the section name are added to the
  embedded text; the content that is stored and given to the model is the original text.

## The hybrid search experiment

Whether the image has full-text search is checked in the runner with
`FULLTEXTSERVICEPROPERTY('IsFullTextInstalled')`. To avoid depending on it, the lexical side was written as
in-memory BM25 (for Turkish: lowercasing, dropping the suffix after an apostrophe, diacritic folding, a 4-character
stem approximation) and fused with the vector ranking using RRF (k = 60). The full-text component is not installed
in the image used (measured). The result: hybrid lowered Hit@1 from 89.5% to 81.6%; `Knowledge:HybridSearch` is off
by default (details in the ["Measurement"](#measurement) section).

## How "I don't know" is guaranteed

1. **Similarity threshold** (`Knowledge:MinSimilarity`, 0.40 by measurement): if the best chunk's cosine similarity
   is below the threshold, the model is never called. It is cheap and deterministic; it cuts off out-of-domain
   questions ("İstanbul'da hava nasıl", "What is the weather like in Istanbul").
2. **Model gate**: the output is bound to a JSON schema and the `answerable` field is required. The system prompt
   says "if the answer is not in the sources, `answerable=false`". This gate catches the near misses the threshold
   cannot cut ("Poyraz'da öğrenci indirimi", "student discount at Poyraz": there is a discount section but nothing
   about students).
3. The refusal text is fixed at both gates (Turkish/English depending on the language of the question; the model's
   own refusal sentence is not used) and the source list comes back empty; the model cannot make up a source while
   refusing.

The language and number rules are repeated both at the start of the prompt and at the end of the user message
(small models forget a rule given at the start of a long context): "answer in the language of the question",
"relay amounts, durations and percentages as written in the source". The prompt itself is written in Turkish.
Temperature 0.

## Measurement

How to run it and the metric definitions: [`eval/README-rag.md`](../../eval/README-rag.md). Sets: the `policy` (8)
and `unanswerable` (3) samples of the shared assistant set + `eval/retrieval_eval.jsonl` written for retrieval
(30 + 8); 38 answerable and 11 unanswerable questions in total. Models `bge-m3` and `gemma3:4b`, SQL Server 2025
(Testcontainers). Raw reports: [`eval/reports/`](../../eval/reports/) (26 December 2026).

### Retrieval (n = 38)

| Setting | Hit@1 | Hit@3 | MRR | Coverage@6 |
|---|---|---|---|---|
| Embedding without headings, 1200/200, vector | 84.2% | 92.1% | 0.873 | 90.8% |
| **Embedding with headings, 1200/200, vector (default)** | **89.5%** | **100%** | **0.943** | **99.3%** |
| Embedding with headings, 300/60, vector | 89.5% | 100% | 0.943 | 99.3% |
| Embedding without headings, 300/60, vector | 81.6% | 92.1% | 0.855 | 89.5% |
| Embedding with headings, 1200/200, hybrid (BM25 + RRF) | 81.6% | 97.4% | 0.890 | 96.1% |
| Embedding with headings, vector, company filter off | 89.5% | 100% | 0.943 | 99.3% |

How to read it:

- **The heading prefix is the biggest gain:** Hit@1 +5.3 points, Hit@3 92% → 100%. Kept.
- **Chunk size makes no difference:** because the sections are short, 300/60 produces only 6 more chunks (57 → 63)
  and the result is the same. 1200/200 stayed, for fewer chunks and the simplicity of section = chunk.
- **Hybrid made it worse:** Hit@1 89.5% → 81.6%. On short questions written in everyday language BM25 pulls the
  wrong section forward, and equally weighted RRF displaces the vector ranking's correct first hit. The default is
  vector only; the code stays behind a setting. (RagLLM had solved the same problem with weighted RRF; with 57
  chunks it was not considered necessary here.)
- **The company filter did not change the ranking** (the heading prefix already carries the company name); the
  filter is still on, because the wrong company's chunk never reaching the model is a correctness guarantee.
- All 4 questions that were not found in first place are in the top 3; one is misspelled and written without
  Turkish characters ("poyraz la kedimi goturcem kac para", roughly "gonna take my cat with poyraz how much").

### Similarity threshold

| | n | Lowest | Median | Highest |
|---|---|---|---|---|
| Answerable | 38 | 0.458 | 0.686 | 0.777 |
| Unanswerable | 11 | 0.342 | 0.582 | 0.634 |

| Threshold | Correct refusal (n = 11) | False refusal (n = 38) |
|---|---|---|
| **0.40 (chosen)** | 1 | 0 |
| 0.50 (initial value) | 3 | 2 |
| 0.60 | 9 | 4 |
| 0.64 | 11 | 9 |

The two distributions overlap: near misses ("Poyraz'da öğrenci indirimi", 0.58) get a higher similarity than many
real questions. The threshold is not a separator on its own; **0.40** was chosen as the highest value that produces
no false refusal. Its job is to cut off out-of-domain questions without calling the model (weather: 0.34); the near
misses are left to the model's `answerable` decision.

### Answer generation (`gemma3:4b`, temperature 0)

| Run | Fact transfer | Samples passing all facts | False refusal (n = 38) | Correct refusal (n = 11) |
|---|---|---|---|---|
| 1. Initial prompt, threshold 0.50 | 35/43 (81.4%) | 24/32 | 6 (2 threshold, 4 model) | 11/11 (3 threshold, 8 model) |
| **2. Threshold 0.40 + prompt fixes (chosen)** | **38/43 (88.4%)** | **27/32** | **4 (all model)** | **11/11 (1 threshold, 10 model)** |
| 3. `answer` first, then `answerable` in the schema | 35/43 (81.4%) | 24/32 | 1 | 5/11 |

- The prompt fixes in run 2: "if the source says something cannot be done, that is an answer too", "for a rule with
  ranges, first determine which range the value falls into", "do not write source numbers in the answer text". In
  addition, when the model refuses, the fixed text is returned instead of its own sentence (run 1 showed meaningless
  refusal texts such as `"answerable"`).
- Run 3 is an instructive failure: moving the decision field behind the answer brought false refusals down from 4
  to 1, but the model first made up an answer and then approved it ("Hayır, otobüslerde hamile yolcu taşınmaz", "No,
  pregnant passengers are not carried on buses"). Since fabrication is far more expensive than a false refusal, it
  was reverted.
- With the threshold off, 11/11 are still refused; the threshold's contribution is not correctness but cost (no
  model call for an out-of-domain question).

### Latency (run 2, sequential single requests, models warm)

| Step | n | p50 | p95 | Highest |
|---|---|---|---|---|
| Question embedding (`bge-m3`) | 49 | 13 ms | 20 ms | 24 ms |
| Vector search (SQL Server, 57 chunks) | 49 | 1 ms | 2 ms | 2 ms |
| Answer generation (`gemma3:4b`) | 48 | 878 ms | 1413 ms | 3453 ms |
| End to end | 48 | 880 ms | 1415 ms | 3475 ms |

Ingestion: 11 documents, 57 chunks, 2.9-3.2 s of embedding in total; 0 embeddings on the second run. Cold start is
separate: the first answer after Ollama restarted took 7.2 s (including loading the model into memory).

### The limits the measurement shows

- **The fact metric is optimistic.** The `must_include` substring search passes an answer that contains the right
  number but contradicts itself. Example (run 2, policy-02): the answer contains "%30 kesinti" ("30% deduction") but
  starts with "15 saat önce iptal mümkün değildir" ("cancelling 15 hours before is not possible"). Real quality
  needs a judged measurement (that is the job of the assistant evaluation).
- **The small model's number comparison errors.** The remaining errors come from generation, not from retrieval:
  although the right section is in the context, the model mixes up two companies' numbers (policy-06, ret-24) or
  skips part of a multi-part rule (policy-05, policy-08). While retrieval gives 100% Hit@3, the answer stays at 88%;
  the bottleneck is `gemma3:4b`.
- **The remaining 4 false refusals** are questions of the "can the assistant make the payment for me" kind, whose
  answer is "no".
- The evaluation set is small (49 questions) and its questions were written by the person who wrote the system; the
  percentages show a direction, not certainty.

## Framework status: Semantic Kernel and Microsoft Agent Framework

The project brief suggested Semantic Kernel; before reaching for the package, its current status was checked
(December 2026):

- **Semantic Kernel is still published and supported** (1.83.0), but it is no longer where Microsoft points new
  agent projects.
- **Microsoft presents Agent Framework as its successor** (`Microsoft.Agents.AI`, version 1.0 in April 2026, 1.29.0 at the
  time this note was written). It merges Semantic Kernel and AutoGen; Microsoft recommends it for new projects and
  publishes a migration guide.
- **Both sit on top of the `Microsoft.Extensions.AI` abstractions.** An Agent Framework agent takes an `IChatClient`
  directly; Semantic Kernel's own embedding interface (`ITextEmbeddingGenerationService`) was deprecated and
  replaced with `IEmbeddingGenerator`.

The conclusion: the RAG pipeline uses neither framework, only `IChatClient` and `IEmbeddingGenerator`. The assistant
(tool calling, routing) is written with Agent Framework and takes the `IChatClient` registered in DI as is; even if
the framework changes, the RAG side is not touched.

Sources:
[Semantic Kernel and Microsoft Agent Framework](https://devblogs.microsoft.com/semantic-kernel/semantic-kernel-and-microsoft-agent-framework/),
[Agent Framework 1.0 announcement](https://visualstudiomagazine.com/articles/2026/04/06/microsoft-ships-production-ready-agent-framework-1-0-for-net-and-python.aspx),
[embedding interface migration guide](https://learn.microsoft.com/en-us/semantic-kernel/support/migration/text-embedding-obsolete-migration-guide).

## Differences from the Python RagLLM

What they share: the same Ollama server and models (`bge-m3`, `gemma3:4b`), the 1200/200 chunk size, the idea of
adding heading context to the embedded text, RRF, a prompt with numbered sources, the rule of answering in the
language of the question.

| | RagLLM (Python, FastAPI) | TripWise (.NET) |
|---|---|---|
| Purpose | General document chat: PDF/DOCX/OCR, URLs, collections | A single domain: 11 Markdown policy documents, one tool of the assistant |
| Vector store | PostgreSQL + pgvector, HNSW index (approximate); optional Qdrant | SQL Server 2025 `vector(1024)`, exact search without an index |
| Lexical side | PostgreSQL full-text (`tsvector`, `ts_rank_cd`) | In-memory BM25 (the corpus is small; no dependency on the full-text component) |
| Fusion | Weighted RRF (`rrf_k=2`, vector 1.0 / keyword 0.3), hybrid by default | Equally weighted RRF (k = 60), vector only by default |
| Extra stages | Query rewriting, multi-query/HyDE, cross-encoder reranker | None; the pipeline is embed → search → generate |
| Chunking | Four strategies (recursive, markdown, sentence, semantic), chosen at upload | One strategy: first the `##` section, then size; company/category from the front matter |
| Filtering | Collection / document ids | `JOIN` to the company table; platform documents are always included |
| Refusal | Prompt rule + a source and number check after the answer | Similarity threshold before the model is called + a schema-bound `answerable` field |
| Sources | `[n]` inside the text, extracted afterwards | A `sources` array in the JSON schema → file, title, section |
| Output | NDJSON stream, chat history, traces table | A single JSON response; chat and tool calling are the assistant's job ([note 09](09-tool-calling-assistant.md)) |
| Client | Hand-written `httpx` Ollama client | `Microsoft.Extensions.AI` abstractions (`IChatClient`, `IEmbeddingGenerator`) + OllamaSharp |
| Errors | HTTP exceptions | `Result` → `ProblemDetails`; 503 when Ollama is down |
| Ingestion | Per upload; the same content hash counts as a duplicate | Folder sync: unchanged is skipped, changed is refreshed, removed is deleted |

Deliberately left out: the reranker and query expansion (with fewer than 100 chunks they do not pay back the extra
latency and VRAM), HNSW (exact search already takes milliseconds), multiple chunking strategies (the documents have
a single format and it is in our hands).

## What may be asked in the interview

- **Why is there no orchestration framework on the RAG side?** The pipeline is just three calls: embed, search,
  generate. Microsoft presents Agent Framework as the successor of Semantic Kernel for new projects; both are built on
  top of the `Microsoft.Extensions.AI` abstractions. The RAG side depends only on these abstractions, so the
  provider (Ollama → Azure OpenAI) changes in the DI registration.
- **Why is the threshold not enough on its own?** In near misses the topic is the same, so the similarity is high;
  only a model that reads the text can tell whether the answer is in it.
- **What if the model changes?** Because the settings signature changes, the next ingestion re-embeds all the
  documents; the `vector(1024)` column size needs a migration for a model with a different dimension.
- **Is there no model in the tests?** The integration tests run on a real SQL Server with a deterministic fake
  embedder (a hashed bag of words) and a fake chat client; the real Ollama tests are in a separate category
  (`TRIPWISE_OLLAMA_TESTS=1`).
