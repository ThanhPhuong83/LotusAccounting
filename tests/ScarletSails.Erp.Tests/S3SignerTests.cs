using ScarletSails.Erp.Api.Infrastructure;
using Xunit;

namespace ScarletSails.Erp.Tests;

/// <summary>Ví dụ mẫu chữ ký SigV4 trong tài liệu AWS S3 ("Signature Calculations for the Authorization Header: Transferring Payload in a Single Chunk").</summary>
public class S3SignerTests
{
    private const string Ak = "AKIAIOSFODNN7EXAMPLE", Sk = "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY";
    private static readonly DateTime When = new(2013, 5, 24, 0, 0, 0, DateTimeKind.Utc);
    private const string EmptyHash = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

    [Fact]
    public void Get_object_example()
    {
        var a = S3Signer.Authorization("GET", "/test.txt", new Dictionary<string, string>(),
            new Dictionary<string, string> { ["host"] = "examplebucket.s3.amazonaws.com", ["range"] = "bytes=0-9", ["x-amz-content-sha256"] = EmptyHash, ["x-amz-date"] = "20130524T000000Z" },
            EmptyHash, Ak, Sk, "us-east-1", When);
        Assert.Equal("AWS4-HMAC-SHA256 Credential=AKIAIOSFODNN7EXAMPLE/20130524/us-east-1/s3/aws4_request,SignedHeaders=host;range;x-amz-content-sha256;x-amz-date,"
                     + "Signature=f0e8bdb87c964420e857bd35b5d6ed310bd44f0170aba48dd91039c6036bdb41", a);
    }

    [Fact]
    public void Put_object_example()
    {
        var body = System.Text.Encoding.UTF8.GetBytes("Welcome to Amazon S3.");
        var hash = S3Signer.Sha256Hex(body);
        Assert.Equal("44ce7dd67c959e0d3524ffac1771dfbba87d2b6b4b4e99e42034a8b803f8b072", hash);
        var a = S3Signer.Authorization("PUT", "/" + S3Signer.UriEncode("test$file.text", true), new Dictionary<string, string>(),
            new Dictionary<string, string> { ["date"] = "Fri, 24 May 2013 00:00:00 GMT", ["host"] = "examplebucket.s3.amazonaws.com", ["x-amz-content-sha256"] = hash,
                ["x-amz-date"] = "20130524T000000Z", ["x-amz-storage-class"] = "REDUCED_REDUNDANCY" }, hash, Ak, Sk, "us-east-1", When);
        Assert.EndsWith("Signature=98ad721746da40c64f1a55b78f14c238d841ea1380cd77a1b5971af0ece108bd", a);
    }

    [Fact]
    public void List_objects_example_query_is_sorted_and_encoded()
    {
        // Ví dụ "GET Bucket (List Objects)": ?max-keys=2&prefix=J
        var a = S3Signer.Authorization("GET", "/", new Dictionary<string, string> { ["prefix"] = "J", ["max-keys"] = "2" },
            new Dictionary<string, string> { ["host"] = "examplebucket.s3.amazonaws.com", ["x-amz-content-sha256"] = EmptyHash, ["x-amz-date"] = "20130524T000000Z" },
            EmptyHash, Ak, Sk, "us-east-1", When);
        Assert.EndsWith("Signature=34b48302e7b5fa45bde8084f4b7868a86f0a534bc59db6670ed5711ef69dc6f7", a);
    }
}
