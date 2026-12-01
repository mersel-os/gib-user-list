namespace MERSEL.Services.GibUserList.Infrastructure.Services;

/// <summary>
/// Arşiv depolama yapılandırma seçenekleri.
/// FileSystem veya S3 arasında Provider değerine göre seçim yapılır.
/// </summary>
public sealed class ArchiveStorageOptions
{
    public const string SectionName = "ArchiveStorage";

    /// <summary>"FileSystem" (varsayılan) veya "S3"</summary>
    public string Provider { get; set; } = "FileSystem";

    /// <summary>FileSystem: dosyaların saklanacağı dizin yolu</summary>
    public string BasePath { get; set; } = "/data/gib-archives";

    /// <summary>Her iki provider için arşiv saklama süresi (gün). Eski dosyalar otomatik silinir.</summary>
    public int RetentionDays { get; set; } = 7;

    /// <summary>S3: bucket adı</summary>
    public string BucketName { get; set; } = string.Empty;

    /// <summary>S3: AWS bölgesi</summary>
    public string Region { get; set; } = string.Empty;

    /// <summary>S3: MinIO gibi self-hosted S3 uyumlu servisler için özel endpoint URL'si</summary>
    public string? ServiceUrl { get; set; }

    /// <summary>
    /// S3: Bucket adını adresin yoluna koy (path-style: https://endpoint/bucket/anahtar). Boşsa ServiceUrl
    /// verildiğinde true (MinIO), verilmediğinde AWS SDK öntanımı. Path-style'ı kabul etmeyen servislerde
    /// (ör. Huawei OBS) false: istek https://bucket.endpoint/anahtar adresine gider (virtual-hosted).
    /// </summary>
    public bool? ForcePathStyle { get; set; }

    /// <summary>
    /// S3: Yükleme checksum'ı. WhenSupported (AWS SDK öntanımı) yüklemelere CRC32 ekler (x-amz-trailer,
    /// x-amz-checksum-crc32); WhenRequired yalnız servis isterse ekler. Bu başlıkları tanımayan S3 uyumlu
    /// servislerde WhenRequired.
    /// </summary>
    public S3ChecksumCalculation ChecksumCalculation { get; set; } = S3ChecksumCalculation.WhenSupported;

    /// <summary>
    /// S3: Yüklemeyi parçalı imzayla gönder (Content-Encoding: aws-chunked; AWS SDK öntanımı). false: tek parça,
    /// gövdenin SHA-256 özeti başlıkta. aws-chunked'ı desteklemeyen S3 uyumlu servislerde false.
    /// </summary>
    public bool UseChunkEncoding { get; set; } = true;

    /// <summary>
    /// S3: Erişim anahtarı. Boş bırakılırsa AWS SDK varsayılan credential zinciri kullanılır
    /// (ortam değişkenleri AWS_ACCESS_KEY_ID/AWS_SECRET_ACCESS_KEY, IAM role, ~/.aws/credentials).
    /// MinIO gibi self-hosted çözümler için zorunludur.
    /// </summary>
    public string? AccessKey { get; set; }

    /// <summary>S3: Gizli anahtar. AccessKey ile birlikte kullanılır.</summary>
    public string? SecretKey { get; set; }
}

/// <summary>S3 yükleme checksum'ı: AWS SDK'nın RequestChecksumCalculation / ResponseChecksumValidation ayarı.</summary>
public enum S3ChecksumCalculation
{
    WhenSupported,
    WhenRequired
}
