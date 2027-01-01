using YamlDotNet.RepresentationModel;

/// <summary>Image names and versions from compose.images.yaml, which Dependabot keeps up to date.</summary>
internal sealed class ContainerImages(string file)
{
    private readonly YamlMappingNode _services = Load(file);

    public (string Name, string Tag) this[string service]
    {
        get
        {
            string image = _services.Children.TryGetValue(service, out var node) && node["image"] is YamlScalarNode { Value: { } value }
                ? value
                : throw new InvalidOperationException($"{file} has no image for '{service}'.");
            int separator = image.LastIndexOf(':');
            return separator > image.LastIndexOf('/')
                ? (image[..separator], image[(separator + 1)..])
                : throw new InvalidOperationException($"{file}: the image of '{service}' has no version.");
        }
    }

    private static YamlMappingNode Load(string file)
    {
        using var reader = File.OpenText(file);
        var yaml = new YamlStream();
        yaml.Load(reader);
        return (YamlMappingNode)yaml.Documents[0].RootNode["services"];
    }
}
