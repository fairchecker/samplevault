using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using SampleVault.Api.Contracts;
using SampleVault.Domain.Enums;

namespace SampleVault.IntegrationTests;

public sealed class ApiEndpointsTests : IClassFixture<SampleVaultWebApplicationFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly SampleVaultWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public ApiEndpointsTests(SampleVaultWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task UploadBackgroundProcessingDownloadRangeAndBatchZip_WorkEndToEnd()
    {
        // Build a real 128 BPM A-minor synthetic WAV loop
        var wavBytes = BuildMusicalLoopWav(bpm: 128.0, durationSeconds: 5.0, sampleRate: 44100);

        // 1. Upload via multipart/form-data
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(wavBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(fileContent, "file", "house_loop_128_am.wav");
        form.Add(new StringContent("house,loop"), "tags");

        var uploadResponse = await _client.PostAsync("/api/v1/samples", form);
        Assert.Equal(HttpStatusCode.Created, uploadResponse.StatusCode);

        var created = await uploadResponse.Content.ReadFromJsonAsync<SampleResponse>(JsonOptions);
        Assert.NotNull(created);
        Assert.Equal("house_loop_128_am", created!.Name);
        Assert.Equal(CompressionAlgorithm.Lz4, created.CompressionAlgorithm);
        Assert.Equal(wavBytes.Length, created.OriginalSizeBytes);
        Assert.Contains("house", created.Tags);
        Assert.Contains("loop", created.Tags);

        // 2. Duplicate upload returns 200 OK with X-SampleVault-Duplicate header
        using var dupForm = new MultipartFormDataContent();
        dupForm.Add(new ByteArrayContent(wavBytes), "file", "duplicate_copy.wav");
        var dupResponse = await _client.PostAsync("/api/v1/samples", dupForm);
        Assert.Equal(HttpStatusCode.OK, dupResponse.StatusCode);
        Assert.True(dupResponse.Headers.Contains("X-SampleVault-Duplicate"));

        // 3. Wait briefly for background SampleProcessingWorker to finish Waveform + BPM + Key analysis
        SampleResponse? processed = null;
        for (var attempt = 0; attempt < 40; attempt++)
        {
            processed = await _client.GetFromJsonAsync<SampleResponse>(
                $"/api/v1/samples/{created.Id}?includeWaveform=true",
                JsonOptions);

            if (processed?.ProcessingStatus == ProcessingStatus.Completed)
            {
                break;
            }

            await Task.Delay(150);
        }

        Assert.NotNull(processed);
        Assert.Equal(ProcessingStatus.Completed, processed!.ProcessingStatus);
        Assert.NotNull(processed.Bpm);
        Assert.InRange(processed.Bpm!.Value, 125.0, 131.0);
        Assert.Equal("Am", processed.MusicalKey);
        Assert.Equal("8A", processed.CamelotKey);
        Assert.NotNull(processed.Waveform);
        Assert.Equal(256, processed.Waveform!.BucketCount);

        // 4. Dedicated waveform endpoint
        var wf = await _client.GetFromJsonAsync<WaveformResponse>(
            $"/api/v1/samples/{created.Id}/waveform",
            JsonOptions);
        Assert.NotNull(wf);
        Assert.Equal(256, wf!.Peaks.Length);

        // 5. External full download with streaming decompression
        var downloadResponse = await _client.GetAsync($"/api/v1/samples/{created.Id}/download");
        Assert.Equal(HttpStatusCode.OK, downloadResponse.StatusCode);
        Assert.Equal("Lz4", downloadResponse.Headers.GetValues("X-SampleVault-Compression").Single());
        Assert.NotNull(downloadResponse.Headers.ETag);

        var downloadedBytes = await downloadResponse.Content.ReadAsByteArrayAsync();
        Assert.Equal(wavBytes, downloadedBytes);

        // 6. ETag conditional GET -> 304 Not Modified
        using var conditionalReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/samples/{created.Id}/download");
        conditionalReq.Headers.IfNoneMatch.Add(downloadResponse.Headers.ETag!);
        var notModified = await _client.SendAsync(conditionalReq);
        Assert.Equal(HttpStatusCode.NotModified, notModified.StatusCode);

        // 7. HTTP Range streaming request -> 206 Partial Content (exact 44-byte WAV header)
        using var rangeReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/samples/{created.Id}/stream");
        rangeReq.Headers.Range = new RangeHeaderValue(0, 43);
        var rangeResponse = await _client.SendAsync(rangeReq);
        Assert.Equal(HttpStatusCode.PartialContent, rangeResponse.StatusCode);
        var headerSlice = await rangeResponse.Content.ReadAsByteArrayAsync();
        Assert.Equal(44, headerSlice.Length);
        Assert.Equal(wavBytes[..44], headerSlice);

        // 8. Batch ZIP streaming download
        var zipResponse = await _client.PostAsJsonAsync(
            "/api/v1/samples/download/batch",
            new BatchDownloadRequest([created.Id]));
        Assert.Equal(HttpStatusCode.OK, zipResponse.StatusCode);
        Assert.Equal("application/zip", zipResponse.Content.Headers.ContentType?.MediaType);

        await using var zipStream = await zipResponse.Content.ReadAsStreamAsync();
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read);
        var entry = Assert.Single(archive.Entries);
        Assert.Equal("house_loop_128_am.wav", entry.Name);
        using var entryMem = new MemoryStream();
        await entry.Open().CopyToAsync(entryMem);
        Assert.Equal(wavBytes, entryMem.ToArray());
    }

    [Fact]
    public async Task WatchedFolders_CreateScanAndSystemStats_WorkCorrectly()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"samplevault_api_folder_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var wav = BuildMusicalLoopWav(bpm: 120.0, durationSeconds: 2.0, sampleRate: 44100);
            await File.WriteAllBytesAsync(Path.Combine(tempDir, "scanned_beat.wav"), wav);

            var createResp = await _client.PostAsJsonAsync(
                "/api/v1/watched-folders",
                new CreateWatchedFolderRequest(
                    Name: "Local Beats",
                    Path: tempDir,
                    IncludeSubdirectories: true,
                    IsEnabled: true,
                    DefaultTags: ["local-scan"],
                    ScanImmediately: true));

            var createBody = await createResp.Content.ReadAsStringAsync();
            Assert.True(createResp.StatusCode == HttpStatusCode.Created, $"Expected 201 Created, got {(int)createResp.StatusCode}: {createBody}");
            var folder = JsonSerializer.Deserialize<WatchedFolderResponse>(createBody, JsonOptions);
            Assert.NotNull(folder);
            Assert.Equal(1, folder!.LastScanFilesFound);
            Assert.Equal(1, folder.LastScanFilesImported);

            var stats = await _client.GetFromJsonAsync<SystemStatsResponse>("/api/v1/system/stats", JsonOptions);
            Assert.NotNull(stats);
            Assert.True(stats!.Library.TotalSamples >= 1);
            Assert.Equal(CompressionAlgorithm.Lz4, stats.Library.ActiveDefaultCodec);

            var health = await _client.GetAsync("/health/live");
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);

            var openApi = await _client.GetAsync("/openapi/v1.json");
            Assert.Equal(HttpStatusCode.OK, openApi.StatusCode);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static byte[] BuildMusicalLoopWav(double bpm, double durationSeconds, int sampleRate)
    {
        var totalSamples = (int)(durationSeconds * sampleRate);
        var beatPeriod = sampleRate * 60.0 / bpm;
        var chordNotes = new[] { 57, 60, 64, 69 }; // A minor
        var chordFreqs = chordNotes.Select(n => 440.0 * Math.Pow(2.0, (n - 69) / 12.0)).ToArray();
        var rng = new Random(7);

        var dataSize = totalSamples * 2;
        var bytes = new byte[44 + dataSize];
        var span = bytes.AsSpan();

        "RIFF"u8.CopyTo(span[..4]);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(4, 4), 36 + dataSize);
        "WAVE"u8.CopyTo(span.Slice(8, 4));
        "fmt "u8.CopyTo(span.Slice(12, 4));
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(16, 4), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(20, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(22, 2), 1);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(24, 4), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(28, 4), sampleRate * 2);
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(32, 2), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(34, 2), 16);
        "data"u8.CopyTo(span.Slice(36, 4));
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(40, 4), dataSize);

        var mix = new float[totalSamples];

        // Harmonic pad in A minor
        for (var i = 0; i < totalSamples; i++)
        {
            var t = (double)i / sampleRate;
            var chordVal = 0.0;
            foreach (var f in chordFreqs)
            {
                chordVal += Math.Sin(2.0 * Math.PI * f * t);
            }

            mix[i] = (float)(chordVal / chordFreqs.Length * 0.30);
        }

        // Kick transients on beat
        for (var beat = 0; ; beat++)
        {
            var start = (int)Math.Round(beat * beatPeriod);
            if (start >= totalSamples)
            {
                break;
            }

            var hitLen = Math.Min((int)(0.10 * sampleRate), totalSamples - start);
            for (var i = 0; i < hitLen; i++)
            {
                var t = (double)i / sampleRate;
                var env = Math.Exp(-t * 35.0);
                var freq = 55.0 + 180.0 * Math.Exp(-t * 45.0);
                var kick = Math.Sin(2.0 * Math.PI * freq * t);
                var click = i < 350 ? (rng.NextDouble() * 2.0 - 1.0) * Math.Exp(-t * 150.0) : 0.0;
                mix[start + i] = Math.Clamp(mix[start + i] + (float)((kick * 0.65 + click * 0.45) * env), -1.0f, 1.0f);
            }
        }

        for (var i = 0; i < totalSamples; i++)
        {
            var pcm16 = (short)Math.Round(Math.Clamp(mix[i], -1.0f, 1.0f) * 32767.0f);
            BinaryPrimitives.WriteInt16LittleEndian(span.Slice(44 + i * 2, 2), pcm16);
        }

        return bytes;
    }
}
