# SampleVault

High-performance audio sample library backend built with **ASP.NET Core (.NET 10)** and **PostgreSQL 17**.

SampleVault stores audio samples compressed directly in PostgreSQL for ultra-fast streaming decompression, runs parallel background audio analysis (**Waveform**, **BPM**, **Musical Key & Camelot notation**), exposes an external streaming/download API (with `ETag`, HTTP `Range`, and on-the-fly batch ZIP packs), and includes an automatic watched-folder scanner worker.

---

## Key Features

- **Fast Compressed Storage in PostgreSQL (`LZ4` + `Zstd`)**
  - Switchable compression strategy via configuration (`Compression:DefaultAlgorithm`: `Lz4` by default, or `Zstd`).
  - Each `sample_blobs` row stores its own codec (`lz4` / `zstd` / `none`), allowing seamless config switches without re-encoding existing samples.
  - Dedicated `sample_blobs` table with PostgreSQL **`STORAGE EXTERNAL`** on `compressed_data` to eliminate TOAST double-compression overhead.
  - Zero-LOH streaming reads via Npgsql `CommandBehavior.SequentialAccess` piped straight through `LZ4Stream.Decode` / `ZstdSharp.DecompressionStream` into HTTP responses.
- **Parallel Background Audio DSP Pipeline**
  - Persistent PostgreSQL job queue (`sample_processing_jobs`) using atomic **`FOR UPDATE SKIP LOCKED`** with stale-lease crash recovery, exponential backoff retries, and an in-process `Channel<Guid>` wake-up signal.
  - Configurable `MaxDegreeOfParallelism` worker pool (`SampleProcessingWorker`).
  - Universal audio decoding via **FFmpeg / FFprobe** (`.wav`, `.mp3`, `.flac`, `.ogg`, `.aiff`, `.m4a`, `.opus`, `.wma`, etc.) with a built-in zero-overhead pure-C# PCM/Float WAV fast-path decoder.
  - Concurrent per-sample analysis (`Task.WhenAll`):
    - **Waveform**: Normalized peak & RMS bucket arrays stored natively as PostgreSQL `real[]`.
    - **BPM**: STFT log-compressed spectral flux onset strength + smoothed unbiased autocorrelation with harmonic comb reinforcement, octave disambiguation, and parabolic sub-frame refinement.
    - **Musical Key**: 8192-pt Hann STFT log-frequency chromagram + Krumhansl-Schmuckler major/minor correlation with **Camelot wheel** notation (`8A`, `8B`, `11A`, etc.).
- **External Download & Streaming API**
  - `GET /api/v1/samples/{id}/download` — streaming attachment download with exact `Content-Length`, `ETag` (`304 Not Modified`), and HTTP `Range` (`206 Partial Content`).
  - `GET /api/v1/samples/{id}/stream` — inline playback streaming with full byte-range seeking.
  - `POST /api/v1/samples/download/batch` — streams multiple samples as an uncompressed ZIP pack on the fly via `System.IO.Pipelines.Pipe`.
  - `GET /api/v1/samples/{id}/waveform` — returns precomputed peak & RMS waveform data.
- **Automatic Folder Scanner Worker**
  - Watches directories registered via REST API (`/api/v1/watched-folders`) or seeded in `appsettings.json` / Docker environment variables.
  - Combines periodic sweeps (`PeriodicTimer`) with debounced real-time `FileSystemWatcher` events, file stability checks, and SHA-256 content deduplication.
- **Interactive OpenAPI + Scalar Docs**
  - Available at `/scalar/v1` (OpenAPI spec at `/openapi/v1.json`).

---

## Architecture

```text
src/
├── SampleVault.Domain          # Entities (Sample, SampleBlob, SampleWaveform, SampleProcessingJob, WatchedFolder), enums, value objects
├── SampleVault.Application     # Abstractions, options, ingestion/download services, query & stats models
├── SampleVault.Infrastructure  # EF Core + Npgsql persistence, LZ4/Zstd compressors, FFmpeg/WAV decoders, C# DSP engine, background workers
└── SampleVault.Api             # ASP.NET Core controllers, DTO contracts, ProblemDetails middleware, OpenAPI/Scalar
tests/
├── SampleVault.UnitTests       # Compression, WAV decoding, Waveform/BPM/Key DSP, ingestion/download/scanner tests
└── SampleVault.IntegrationTests# Full WebApplicationFactory HTTP E2E pipeline tests
```

---

## Quick Start (Docker Compose)

```bash
# Optional: place audio files inside ./samples to test automatic folder scanning
mkdir -p samples

# Start PostgreSQL 17 + SampleVault API (includes FFmpeg)
docker compose up --build -d
```

- **Scalar API UI**: `http://localhost:8080/scalar/v1`
- **OpenAPI Spec**: `http://localhost:8080/openapi/v1.json`
- **Health Checks**: `http://localhost:8080/health/live` and `http://localhost:8080/health/ready`

### Switching Compression Codec

LZ4 is enabled by default for maximum decompression throughput (multi-GB/s). To store newly uploaded samples with Zstandard for stronger WAV compression ratios:

```bash
COMPRESSION_CODEC=Zstd docker compose up -d
```

---

## Local Development (.NET 10 SDK)

```bash
dotnet restore SampleVault.sln
dotnet build SampleVault.sln
dotnet test SampleVault.sln

# Run API (expects PostgreSQL running on localhost:5432)
dotnet run --project src/SampleVault.Api
```

---

## REST API Overview

### Samples

| Method | Endpoint | Description |
|---|---|---|
| `POST` | `/api/v1/samples` | Upload single sample (`multipart/form-data`: `file`, `name?`, `tags?`, `compressionAlgorithm?`) |
| `POST` | `/api/v1/samples/batch` | Upload multiple samples in one request |
| `GET` | `/api/v1/samples` | Search & filter (`search`, `tags`, `minBpm`, `maxBpm`, `musicalKey`, `camelotKey`, `extension`, `status`, `isLoop`, `page`, `pageSize`) |
| `GET` | `/api/v1/samples/{id}` | Get metadata (`?includeWaveform=true`) |
| `PATCH` | `/api/v1/samples/{id}` | Update display name and tags |
| `POST` | `/api/v1/samples/{id}/reprocess` | Re-enqueue sample for background waveform/BPM/key analysis |
| `DELETE` | `/api/v1/samples/{id}` | Delete sample, compressed blob, waveform, and job |

### External Downloads & Waveform

| Method | Endpoint | Description |
|---|---|---|
| `GET` | `/api/v1/samples/{id}/download` | Download decompressed sample (`ETag`, `304`, `Range 206`) |
| `GET` | `/api/v1/samples/{id}/stream` | Inline audio streaming (`Range 206` seeking) |
| `GET` | `/api/v1/samples/{id}/waveform` | Fetch precomputed waveform peaks & RMS |
| `POST` | `/api/v1/samples/download/batch` | Stream a ZIP pack for `{ "sampleIds": [...] }` |

### Watched Folders & System

| Method | Endpoint | Description |
|---|---|---|
| `GET` | `/api/v1/watched-folders` | List monitored directories & scan stats |
| `POST` | `/api/v1/watched-folders` | Register a watched folder (optional immediate scan) |
| `PATCH` | `/api/v1/watched-folders/{id}` | Enable/disable or update folder tags |
| `POST` | `/api/v1/watched-folders/{id}/scan` | Trigger immediate scan of a folder |
| `POST` | `/api/v1/watched-folders/scan-all` | Trigger scan across all enabled folders |
| `DELETE` | `/api/v1/watched-folders/{id}` | Remove watched folder (retains imported samples) |
| `GET` | `/api/v1/system/stats` | Library storage savings, codec breakdown, parallelism, FFmpeg status |

### Example Requests

```bash
# Upload a sample with tags
curl -X POST http://localhost:8080/api/v1/samples \
  -F "file=@kick_128_am.wav" \
  -F "tags=drums,house"

# Filter loops between 120 and 132 BPM in A minor (Camelot 8A)
curl "http://localhost:8080/api/v1/samples?minBpm=120&maxBpm=132&camelotKey=8A&isLoop=true"

# External streaming download with ETag
curl -OJ http://localhost:8080/api/v1/samples/<SAMPLE_ID>/download

# Batch ZIP download
curl -X POST http://localhost:8080/api/v1/samples/download/batch \
  -H "Content-Type: application/json" \
  -d '{"sampleIds": ["<ID_1>", "<ID_2>"]}' \
  --output samples-pack.zip
```
