# RAG evaluation

Measures the retrieval and answer generation pipeline over the policy documents. The runner that measures the whole
assistant (tool selection, routing, guardrails) is separate; for the set definitions see [README.md](README.md).

## Sets

| File | Samples used | Note |
|---|---|---|
| `assistant_eval.jsonl` | `policy` (8) + `unanswerable` (3) | The shared assistant set; this runner reads only the RAG categories |
| `retrieval_eval.jsonl` | `policy` (30) + `unanswerable` (8) | Written for retrieval only; the same fields + `tags` |

`retrieval_eval.jsonl` tags: `paraphrase` (asked without using the words in the document), `company_contrast` (the same
question, a different answer per company), `colloquial` (everyday language), `typo` (misspelled, without Turkish
characters), `multi_doc`, `english`; for the unanswerable ones `missing_topic`, `near_miss` (there is a very similar
section but no answer), `out_of_domain`. The company filter is taken from the `company` parameter of the expected
`search_policies` call in the sample.

A unit test checks that every expected source (file + `##` heading) really exists in the corpus
(`PolicyDocumentParserTests.Expected_sources_of_the_eval_sets_exist_in_the_corpus`).

## Running

Requirements: Docker running (Testcontainers starts a temporary SQL Server 2025; the database in the compose stack is
not touched) and an Ollama with `bge-m3` and `gemma3:4b` installed (`OLLAMA_BASE_URL`, default `http://localhost:11434`).

```powershell
dotnet run --project eval/TripWise.Eval
```

Retrieval and threshold only (the chat model is not called, about one minute):

```powershell
dotnet run --project eval/TripWise.Eval -- --skip-answers
```

To try a different threshold in the answer measurement:

```powershell
dotnet run --project eval/TripWise.Eval -- --min-similarity 0.55
```

The report is written as `eval/reports/rag-eval-<date>-<time>.md`.

## What is measured

| Metric | Definition |
|---|---|
| Hit@1, Hit@3 | At least one of the expected (file, section) pairs is in the top K results |
| MRR | The reciprocal of the rank of the first correct result, averaged over the samples |
| Coverage@6 | The share of expected sources found in the top 6 results (for questions that need more than one document) |
| Correct / false rejection | The rate at which the similarity threshold rejects unanswerable questions, and the rate at which it wrongly rejects answerable ones |
| Fact transfer | The rate at which the `must_include` phrases appear in the answer (with the normalization in [README.md](README.md)) |
| Source hit / precision | How well the sources the answer cites overlap with the expected ones |
| Latency | Question embedding, vector search, answer generation: p50, p95 |

The settings that are compared are in the `configs` list in `eval/TripWise.Eval/Program.cs`: adding the heading to the
embedded text on/off, chunk size 1200/200 and 300/60, hybrid on/off, company filter on/off. The answer measurement does
not use an LLM judge; it is a text check only (measurement with a judge is the job of the assistant evaluation).

## Tests that need a real Ollama

They are skipped in the default `dotnet test` run. To enable them:

```powershell
$env:TRIPWISE_OLLAMA_TESTS = "1"; dotnet test --project tests/TripWise.IntegrationTests
```

One of these tests asks three sample questions to the `POST /api/knowledge/ask` endpoint and writes the responses to
`eval/reports/ask-endpoint-samples.md`.
