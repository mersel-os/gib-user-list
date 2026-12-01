using System.Net;
using System.Security.Cryptography;
using Amazon.Runtime;
using Amazon.S3;
using FluentAssertions;
using MERSEL.Services.GibUserList.Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace MERSEL.Services.GibUserList.Infrastructure.Tests.Services;

/// <summary>
/// ArchiveStorage ayarlarının S3 istemcisine ve ürettiği HTTP isteklerine (adres biçimi, imza bölgesi, checksum ve
/// parçalı gönderim başlıkları) yansımasını ağa çıkmadan doğrular.
/// </summary>
public class S3ArchiveStorageConfigTests
{
    private const string FileName = "einvoice/einvoice_users_2026-12-01_102701.xml.gz";
    private static readonly byte[] Body = Enumerable.Range(0, 4096).Select(i => (byte)i).ToArray();

    [Fact]
    public async Task ServiceUrl_without_new_settings_keeps_previous_request_shape()
    {
        var (storage, requests) = Create(new()
        {
            ["Provider"] = "S3",
            ["BucketName"] = "gib-archives",
            ["Region"] = "eu-west-1",
            ["ServiceUrl"] = "http://minio:9000"
        });

        await storage.SaveAsync(FileName, new MemoryStream(Body), CancellationToken.None);

        var put = requests.Should().ContainSingle().Subject;
        put.Uri.AbsoluteUri.Should().Be($"http://minio:9000/gib-archives/{FileName}");
        put.SigningRegion.Should().Be("us-east-1");
        put.Header("Content-Encoding").Should().Be("aws-chunked");
        put.Header("X-Amz-Trailer").Should().Be("x-amz-checksum-crc32");
    }

    [Fact]
    public async Task Obs_settings_send_virtual_hosted_plain_sigv4_requests()
    {
        var (storage, requests) = Create(new()
        {
            ["Provider"] = "S3",
            ["BucketName"] = "gib-archives",
            ["Region"] = "tr-west-1",
            ["ServiceUrl"] = "https://obs.tr-west-1.myhuaweicloud.com",
            ["ForcePathStyle"] = "false",
            ["ChecksumCalculation"] = "WhenRequired",
            ["UseChunkEncoding"] = "false"
        });

        await storage.SaveAsync(FileName, new MemoryStream(Body), CancellationToken.None);
        await using (var downloaded = await storage.GetAsync(FileName, CancellationToken.None))
            downloaded.Should().NotBeNull();

        requests.Should().HaveCount(2);
        var (put, get) = (requests[0], requests[1]);

        put.Method.Should().Be(HttpMethod.Put);
        put.Uri.AbsoluteUri.Should().Be($"https://gib-archives.obs.tr-west-1.myhuaweicloud.com/{FileName}");
        put.SigningRegion.Should().Be("us-east-1");
        put.Header("X-Amz-Content-SHA256").Should().Be(Convert.ToHexStringLower(SHA256.HashData(Body)));
        put.Header("Content-Encoding").Should().BeNull();
        put.Headers.Keys.Should().NotContain(k =>
            k.StartsWith("x-amz-checksum", StringComparison.OrdinalIgnoreCase) ||
            k.Equals("x-amz-trailer", StringComparison.OrdinalIgnoreCase) ||
            k.Equals("x-amz-sdk-checksum-algorithm", StringComparison.OrdinalIgnoreCase));

        get.Method.Should().Be(HttpMethod.Get);
        get.Uri.AbsoluteUri.Should().Be($"https://gib-archives.obs.tr-west-1.myhuaweicloud.com/{FileName}");
        get.SigningRegion.Should().Be("us-east-1");
        get.Header("x-amz-checksum-mode").Should().BeNull();
    }

    [Fact]
    public async Task Aws_region_without_service_url_uses_regional_endpoint()
    {
        var (storage, requests) = Create(new()
        {
            ["Provider"] = "S3",
            ["BucketName"] = "gib-archives",
            ["Region"] = "eu-central-1"
        });

        await storage.SaveAsync(FileName, new MemoryStream(Body), CancellationToken.None);

        var put = requests.Should().ContainSingle().Subject;
        put.Uri.Host.Should().Be("gib-archives.s3.eu-central-1.amazonaws.com");
        put.SigningRegion.Should().Be("eu-central-1");
    }

    [Fact]
    public void Unknown_checksum_calculation_fails_at_binding()
    {
        var act = () => Bind(new() { ["ChecksumCalculation"] = "Sometimes" });

        act.Should().Throw<InvalidOperationException>();
    }

    private static ArchiveStorageOptions Bind(Dictionary<string, string?> settings) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(settings.ToDictionary(
                s => $"{ArchiveStorageOptions.SectionName}:{s.Key}", s => s.Value))
            .Build()
            .GetSection(ArchiveStorageOptions.SectionName)
            .Get<ArchiveStorageOptions>()!;

    private static (S3ArchiveStorage Storage, List<CapturedRequest> Requests) Create(
        Dictionary<string, string?> settings)
    {
        var options = Bind(settings);
        var handler = new CapturingHandler();
        var config = S3ArchiveStorage.CreateConfig(options);
        config.HttpClientFactory = new FixedHttpClientFactory(handler);
        var client = new AmazonS3Client(new BasicAWSCredentials("AKTEST", "SKTEST"), config);

        return (new S3ArchiveStorage(options, NullLogger<S3ArchiveStorage>.Instance, client), handler.Requests);
    }

    private sealed record CapturedRequest(HttpMethod Method, Uri Uri, IReadOnlyDictionary<string, string> Headers)
    {
        public string? Header(string name) => Headers.TryGetValue(name, out var value) ? value : null;

        public string SigningRegion => Headers["Authorization"].Split("Credential=")[1].Split('/')[2];
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public List<CapturedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Content is not null)
                await request.Content.ReadAsByteArrayAsync(ct);

            var headers = request.Headers
                .Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
                .ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
            Requests.Add(new CapturedRequest(request.Method, request.RequestUri!, headers));

            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Body) };
            response.Headers.TryAddWithoutValidation("ETag", $"\"{Convert.ToHexStringLower(MD5.HashData(Body))}\"");
            return response;
        }
    }

    private sealed class FixedHttpClientFactory(HttpMessageHandler handler) : HttpClientFactory
    {
        public override HttpClient CreateHttpClient(IClientConfig clientConfig) => new(handler, disposeHandler: false);
        public override bool UseSDKHttpClientCaching(IClientConfig clientConfig) => false;
        public override bool DisposeHttpClientsAfterUse(IClientConfig clientConfig) => true;
    }
}
