using System.Net;
using NxInstaller.Core.Edl;
using NxInstaller.Core.Install;
using NxInstaller.Core.Packages;
using Xunit;

namespace NxInstaller.Core.Tests;

public class VersionAndVerifyTests
{
    [Theory]
    [InlineData("16.0-20261106.2", "16.0-20261106")]
    [InlineData("16.0-20261106", "16.0-20261029")]
    [InlineData("10", "9")]
    [InlineData("23.2-20261104.2", "23.2-20261104.1")]
    [InlineData("13-20261106", "13-20261103")]
    [InlineData("2026-09-25", "2026-09-03")]
    public void Newer_version_compares_greater(string newer, string older)
    {
        Assert.True(PackageVersions.Compare(newer, older) > 0);
        Assert.True(PackageVersions.Compare(older, newer) < 0);
        Assert.Equal(0, PackageVersions.Compare(newer, newer));
    }

    [Fact]
    public void Read_back_pieces_cover_the_partition_exactly()
    {
        var super = 16UL * 1024 * 1024 * 1024 / 4096;
        var pieces = Installer.VerifyChunks(super).ToList();
        Assert.Equal(16, pieces.Count);
        Assert.All(pieces, p => Assert.Equal(Installer.VerifyChunkSectors, p.Sectors));

        var odd = Installer.VerifyChunks(10, 4).ToList();
        Assert.Equal([(0UL, 4UL), (4UL, 4UL), (8UL, 2UL)], odd);
        Assert.Single(Installer.VerifyChunks(16)); // vbmeta: one small piece
        Assert.Empty(Installer.VerifyChunks(0));
    }

    [Fact]
    public void Reboot_detects_when_edl_port_drops()
    {
        Assert.True(EdlSession.RebootDisconnectedPort(null, "7"));
        Assert.True(EdlSession.RebootDisconnectedPort("8", "7"));
        Assert.False(EdlSession.RebootDisconnectedPort("7", "7"));
        Assert.False(EdlSession.RebootDisconnectedPort(null, null));
    }

    [Fact]
    public async Task Download_throttles_progress_reports_and_emits_final_completion()
    {
        var payload = new byte[4 * 1024 * 1024]; // 4 MiB served in 256 small 16 KiB chunks
        Random.Shared.NextBytes(payload);
        var reports = new List<double>();
        var syncProgress = new SyncProgress<double>(reports.Add);
        var tmp = Path.Combine(Path.GetTempPath(), $"nx-dl-test-{Guid.NewGuid():N}.bin");
        try
        {
            using var http = new HttpClient(new ChunkedHandler(payload, 16 * 1024));
            await Download.ToFileAsync(http, "http://test.invalid/file.bin", tmp, null, syncProgress);
            Assert.NotEmpty(reports);
            Assert.Equal(1.0, reports[^1]);
            Assert.True(reports.Count < 64, $"Expected throttled progress (<64 reports), got {reports.Count}");
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    sealed class SyncProgress<T>(Action<T> onReport) : IProgress<T>
    {
        public void Report(T value) => onReport(value);
    }

    sealed class ChunkedHandler(byte[] data, int chunkSize) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new ChunkedReadStream(data, chunkSize)),
            };
            resp.Content.Headers.ContentLength = data.Length;
            return Task.FromResult(resp);
        }
    }

    sealed class ChunkedReadStream(byte[] data, int chunkSize) : Stream
    {
        int _pos;
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_pos >= data.Length) return 0;
            var n = Math.Min(Math.Min(count, chunkSize), data.Length - _pos);
            Buffer.BlockCopy(data, _pos, buffer, offset, n);
            _pos += n;
            return n;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => data.Length;
        public override long Position { get => _pos; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
