namespace Tessra.Api.Configuration;

public sealed class TessraOptions
{
    public const string Section = "Tessra";

    /// <summary>Public base URL used for every generated link. Never derived from the Host header.</summary>
    public string BaseUrl { get; set; } = "";

    public string DataDirectory { get; set; } = "/data";

    public long MaxUploadBytes { get; set; } = 100L * 1024 * 1024;

    /// <summary>Uploads to local storage are refused when free space would drop below this.</summary>
    public long MinFreeDiskBytes { get; set; } = 512L * 1024 * 1024;

    public StorageOptions Storage { get; set; } = new();

    /// <summary>
    /// 0.0 spike only: a single configured admin password and upload token stand in for
    /// ASP.NET Core Identity and issued, hashed, revocable tokens (backlog item A05).
    /// </summary>
    public SpikeOptions Spike { get; set; } = new();

    public Uri BaseUri => new(BaseUrl.TrimEnd('/') + "/");

    public string BaseOrigin => BaseUri.GetLeftPart(UriPartial.Authority);

    public string Url(string relative) => new Uri(BaseUri, relative.TrimStart('/')).ToString();

    /// <summary>Validates configuration without echoing secret values.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var baseUri) || (baseUri.Scheme != "https" && baseUri.Scheme != "http"))
        {
            errors.Add("Tessra:BaseUrl must be an absolute http(s) URL, e.g. https://files.example.com.");
        }
        if (MaxUploadBytes <= 0)
        {
            errors.Add("Tessra:MaxUploadBytes must be positive.");
        }
        if (string.IsNullOrEmpty(Spike.UploadToken) || Spike.UploadToken.Length < 32)
        {
            errors.Add("Tessra:Spike:UploadToken must be set and at least 32 characters (e.g. `openssl rand -base64 32`).");
        }
        if (string.IsNullOrEmpty(Spike.AdminPassword) || Spike.AdminPassword.Length < 12)
        {
            errors.Add("Tessra:Spike:AdminPassword must be set and at least 12 characters.");
        }
        switch (Storage.Provider)
        {
            case "local":
                break;
            case "s3":
                var s3 = Storage.S3;
                if (!Uri.TryCreate(s3.ServiceUrl, UriKind.Absolute, out var s3Uri))
                {
                    errors.Add("Tessra:Storage:S3:ServiceUrl must be an absolute URL.");
                }
                else if (s3Uri.Scheme != "https" && !s3.AllowInsecureHttp)
                {
                    errors.Add("Tessra:Storage:S3:ServiceUrl must use https unless Tessra:Storage:S3:AllowInsecureHttp is true (private development endpoints only).");
                }
                if (string.IsNullOrEmpty(s3.Bucket))
                {
                    errors.Add("Tessra:Storage:S3:Bucket is required.");
                }
                if (string.IsNullOrEmpty(s3.AccessKey) || string.IsNullOrEmpty(s3.SecretKey))
                {
                    errors.Add("Tessra:Storage:S3:AccessKey and SecretKey are required.");
                }
                break;
            default:
                errors.Add("Tessra:Storage:Provider must be 'local' or 's3'.");
                break;
        }
        return errors;
    }
}

public sealed class StorageOptions
{
    public string Provider { get; set; } = "local";
    public S3Options S3 { get; set; } = new();
}

public sealed class S3Options
{
    public string ServiceUrl { get; set; } = "";
    public string Region { get; set; } = "us-east-1";
    public string Bucket { get; set; } = "";
    public string Prefix { get; set; } = "";
    public bool ForcePathStyle { get; set; } = true;
    public bool AllowInsecureHttp { get; set; }
    public string AccessKey { get; set; } = "";
    public string SecretKey { get; set; } = "";
}

public sealed class SpikeOptions
{
    public string UploadToken { get; set; } = "";
    public string AdminPassword { get; set; } = "";
}
