using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Amazon;
using Amazon.S3;
using Amazon.S3.Model;

// B2 credential/signature diagnostic. Never prints secrets, signatures, auth
// headers, or full URLs. Reports only what the user asked for per step.

var secrets = LoadSecrets();
var keyId = secrets.GetValueOrDefault("Storage:AccessKey") ?? "";
var appKey = secrets.GetValueOrDefault("Storage:SecretKey") ?? "";
var endpoint = secrets.GetValueOrDefault("Storage:Endpoint") ?? secrets.GetValueOrDefault("Storage:ServiceUrl") ?? "";
var regionRaw = secrets.GetValueOrDefault("Storage:Region") ?? "us-east-1";
var bucket = secrets.GetValueOrDefault("Storage:Bucket") ?? "";
var region = regionRaw.StartsWith("s3.") ? regionRaw[3..] : regionRaw;
var prefix = Environment.GetEnvironmentVariable("SMOKE_PREFIX") ?? "smoke-20261201-0732/";

var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };

// ---- Check 1: b2_authorize_account ----
Console.WriteLine("== Check 1: b2_authorize_account");
var keyClean = keyId.Trim() == keyId && !keyId.Contains('\n') && !keyId.Contains('\r');
var appClean = appKey.Trim() == appKey && !appKey.Contains('\n') && !appKey.Contains('\r');
Console.WriteLine($"  stored keyId has no surrounding whitespace/newline: {keyClean}");
Console.WriteLine($"  stored appKey has no surrounding whitespace/newline: {appClean}");

var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{keyId}:{appKey}"));
using (var req = new HttpRequestMessage(HttpMethod.Get, "https://api.backblazeb2.com/b2api/v2/b2_authorize_account"))
{
    req.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);
    using var resp = await http.SendAsync(req);
    var body = await resp.Content.ReadAsStringAsync();
    if (!resp.IsSuccessStatusCode)
    {
        Console.WriteLine($"  b2_authorize_account: FAILURE status={(int)resp.StatusCode}");
        Console.Error.WriteLine("  STOP: credentials failed at b2_authorize_account — the problem is the key, not the SDK.");
        return 1;
    }
    using var doc = JsonDocument.Parse(body);
    var root = doc.RootElement;
    var allowedBucket = root.TryGetProperty("allowed", out var a) && a.TryGetProperty("bucketName", out var bn) ? bn.GetString() : "<none>";
    var caps = new List<string>();
    if (root.TryGetProperty("allowed", out a) && a.TryGetProperty("capabilities", out var c) && c.ValueKind == JsonValueKind.Array)
        foreach (var cap in c.EnumerateArray()) caps.Add(cap.GetString() ?? "");
    var s3Url = root.TryGetProperty("apiInfo", out var ai) && ai.TryGetProperty("storageApi", out var sa) && sa.TryGetProperty("apiUrl", out var u) ? u.GetString() : "<none>";
    Console.WriteLine($"  b2_authorize_account: SUCCESS");
    Console.WriteLine($"  allowed bucket name: {allowedBucket}");
    Console.WriteLine($"  capabilities: [{string.Join(", ", caps)}]");
    Console.WriteLine($"  S3 API URL: {s3Url}");
}

// ---- Check 2a: ORIGINAL setup (ServiceURL + AuthenticationRegion, no v4 override) ----
Console.WriteLine("== Check 2a: original setup (ServiceURL + AuthenticationRegion)");
var cfg = new AmazonS3Config
{
    ServiceURL = endpoint,
    ForcePathStyle = true,
    AuthenticationRegion = region,
};
using var s3 = new AmazonS3Client(keyId, appKey, cfg);

string? uploadId = null;
var key = prefix + "b2check-" + Guid.NewGuid().ToString("N")[..8];
var ok2a = await TryInitiateListAbort(s3, key, prefix, bucket, "2a");
if (!ok2a)
{
    // ---- Check 2b: SignatureVersion 4 ----
    Console.WriteLine("== Check 2b: SignatureVersion=4 + AuthenticationRegion");
    AWSConfigsS3.UseSignatureVersion4 = true;
    var cfg4 = new AmazonS3Config
    {
        ServiceURL = endpoint,
        ForcePathStyle = true,
        AuthenticationRegion = region,
        SignatureVersion = "4",
    };
    using var s3v4 = new AmazonS3Client(keyId, appKey, cfg4);
    var key4 = prefix + "b2check-" + Guid.NewGuid().ToString("N")[..8];
    await TryInitiateListAbort(s3v4, key4, prefix, bucket, "2b");
}

// ---- Check 3: presigned PUT proof (1 byte) ----
Console.WriteLine("== Check 3: presigned PUT (1 byte)");
try
{
    var putKey = prefix + "b2check-put-" + Guid.NewGuid().ToString("N")[..8];
    var url = s3.GetPreSignedURL(new GetPreSignedUrlRequest
    {
        BucketName = bucket, Key = putKey, Verb = HttpVerb.PUT,
        Expires = DateTime.UtcNow.AddMinutes(5),
    });
    using var putReq = new HttpRequestMessage(HttpMethod.Put, url) { Content = new ByteArrayContent(new byte[] { 0x41 }) };
    using var putResp = await http.SendAsync(putReq);
    Console.WriteLine($"  presigned PUT status: {(int)putResp.StatusCode}");
    await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = putKey });
    Console.WriteLine("  test object deleted");
}
catch (AmazonS3Exception ex)
{
    Console.WriteLine($"  presigned PUT: FAILURE ErrorCode={ex.ErrorCode} Message={ex.Message} RequestId={ex.RequestId}");
}
catch (Exception ex)
{
    Console.WriteLine($"  presigned PUT: FAILURE {ex.GetType().Name}: {ex.Message}");
}

return 0;

static async Task<bool> TryInitiateListAbort(IAmazonS3 s3, string key, string prefix, string bucket, string tag)
{
    var ok = true;
    string? uploadId = null;
    try
    {
        var init = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket, Key = key, ContentType = "application/octet-stream",
        });
        uploadId = init.UploadId;
        Console.WriteLine($"  [{tag}] InitiateMultipartUpload: SUCCESS");
    }
    catch (AmazonS3Exception ex)
    {
        ok = false;
        Console.WriteLine($"  [{tag}] InitiateMultipartUpload: FAILURE ErrorCode={ex.ErrorCode} Message={ex.Message} RequestId={ex.RequestId}");
    }
    catch (Exception ex)
    {
        ok = false;
        Console.WriteLine($"  [{tag}] InitiateMultipartUpload: FAILURE {ex.GetType().Name}: {ex.Message}");
    }

    if (uploadId is not null)
    {
        try
        {
            await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket, Prefix = prefix });
            Console.WriteLine($"  [{tag}] ListMultipartUploads: SUCCESS");
        }
        catch (AmazonS3Exception ex)
        {
            ok = false;
            Console.WriteLine($"  [{tag}] ListMultipartUploads: FAILURE ErrorCode={ex.ErrorCode} Message={ex.Message} RequestId={ex.RequestId}");
        }
        try
        {
            await s3.AbortMultipartUploadAsync(new AbortMultipartUploadRequest { BucketName = bucket, Key = key, UploadId = uploadId });
            Console.WriteLine($"  [{tag}] AbortMultipartUpload: SUCCESS");
        }
        catch (AmazonS3Exception ex)
        {
            ok = false;
            Console.WriteLine($"  [{tag}] AbortMultipartUpload: FAILURE ErrorCode={ex.ErrorCode} Message={ex.Message} RequestId={ex.RequestId}");
        }
    }
    return ok;
}

static Dictionary<string, string> LoadSecrets()
{
    var path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Microsoft", "UserSecrets", "chatroom-api-local", "secrets.json");
    var dict = new Dictionary<string, string>();
    if (!File.Exists(path)) return dict;
    using var doc = JsonDocument.Parse(File.ReadAllText(path));
    foreach (var p in doc.RootElement.EnumerateObject())
        dict[p.Name] = p.Value.GetString() ?? "";
    return dict;
}