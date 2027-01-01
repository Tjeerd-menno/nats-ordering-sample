using System.Security.Cryptography;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Publishing;

/// <summary>A random base64 key, the format NATS Manager requires for its credential encryption.</summary>
internal sealed class GeneratedKey(int bytes) : ParameterDefault
{
    public override string GetDefaultValue() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes));

    public override void WriteToManifest(ManifestPublishingContext context) =>
        throw new NotSupportedException("This AppHost is for local runs only.");
}
