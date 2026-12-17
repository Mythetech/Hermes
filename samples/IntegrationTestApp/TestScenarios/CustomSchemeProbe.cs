// Copyright (c) Mythetech. Licensed under the MIT License.
namespace IntegrationTestApp.TestScenarios;

/// <summary>
/// Serves the request handler probe's PNG on a custom scheme that the app names in Prewarm() and registers after Build().
/// </summary>
public static class CustomSchemeProbe
{
    public const string Scheme = "hermes-probe";
    public const string PixelUrl = Scheme + "://localhost/pixel.png";

    public static (Stream? Content, string? ContentType) Handle(string url) =>
        new Uri(url).AbsolutePath == "/pixel.png"
            ? (new MemoryStream(RequestHandlerProbe.Png), "image/png")
            : (null, null);
}
