// Copyright (c) Mythetech. Licensed under the MIT License.
namespace Hermes.Infrastructure;

/// <summary>
/// The custom schemes, other than http and https, that the process's WebView2 environment registers when it is created.
/// WebView2 cannot add one afterwards, so the set is fixed from then on.
/// </summary>
internal sealed class CustomSchemeRegistry
{
    private readonly object _lock = new();
    private readonly SortedSet<string> _schemes = new(StringComparer.Ordinal);
    private bool _fixed;

    /// <summary>Adds a scheme. Once the set is fixed, only a scheme already in it is accepted.</summary>
    public void Add(string scheme)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);
        if (AppOriginPolicy.IsWebScheme(scheme))
            return;

        var name = scheme.ToLowerInvariant();
        lock (_lock)
        {
            if (_schemes.Contains(name))
                return;

            if (_fixed)
            {
                throw new InvalidOperationException(
                    $"The custom scheme '{scheme}' was registered after the WebView2 environment was created. On Windows, " +
                    $"name it at the start of Main with HermesWindow.Prewarm(\"{scheme}\"), or, in an app that doesn't call " +
                    "Prewarm(), register it before the first window is shown.");
            }

            _schemes.Add(name);
        }
    }

    /// <summary>Fixes the set and returns it in a stable order, since every process sharing the environment must register the same list.</summary>
    public IReadOnlyList<string> Fix()
    {
        lock (_lock)
        {
            _fixed = true;
            return [.. _schemes];
        }
    }
}
