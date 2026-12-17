// Copyright (c) Mythetech. Licensed under the MIT License.
using System.Runtime.Versioning;
using Hermes.Infrastructure;
using Hermes.Storage;
using Microsoft.Web.WebView2.Core;

namespace Hermes.Platforms.Windows;

/// <summary>
/// Pre-warms and pools a shared WebView2 environment for faster window creation.
/// Thread-safe singleton with lazy initialization.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WebView2EnvironmentPool
{
    private static readonly Lazy<WebView2EnvironmentPool> s_instance =
        new(() => new WebView2EnvironmentPool(), LazyThreadSafetyMode.ExecutionAndPublication);

    public static WebView2EnvironmentPool Instance => s_instance.Value;

    private readonly SemaphoreSlim _initLock = new(1, 1);
    private CoreWebView2Environment? _sharedEnvironment;
    private Task<CoreWebView2Environment>? _initTask;

    private WebView2EnvironmentPool() { }

    /// <summary>The custom schemes the environment registers, fixed once it starts being created.</summary>
    public CustomSchemeRegistry CustomSchemes { get; } = new();

    /// <summary>
    /// Begin pre-warming the WebView2 environment. Call early in app startup.
    /// Fire-and-forget - must be called from an STA thread.
    /// </summary>
    public void BeginPrewarm(IEnumerable<string> customSchemes)
    {
        foreach (var scheme in customSchemes)
            CustomSchemes.Add(scheme);

        _ = GetOrCreateEnvironmentAsync();
    }

    /// <summary>
    /// Get the pre-warmed environment, or create one if not yet ready.
    /// Returns the shared environment instance.
    /// </summary>
    public async ValueTask<CoreWebView2Environment> GetOrCreateEnvironmentAsync()
    {
        // Fast path: environment already created
        if (_sharedEnvironment is not null)
            return _sharedEnvironment;

        // Check if initialization is in progress
        var existingTask = _initTask;
        if (existingTask is not null)
            return await existingTask;

        await _initLock.WaitAsync();
        try
        {
            // Double-check after acquiring lock
            if (_sharedEnvironment is not null)
                return _sharedEnvironment;

            // Check again if another thread started initialization
            if (_initTask is not null)
            {
                _initLock.Release();
                return await _initTask;
            }

            // Start initialization
            _initTask = CreateEnvironmentAsync(CustomSchemes.Fix());
            _sharedEnvironment = await _initTask;
            return _sharedEnvironment;
        }
        finally
        {
            if (_initLock.CurrentCount == 0)
                _initLock.Release();
        }
    }

    private static async Task<CoreWebView2Environment> CreateEnvironmentAsync(IReadOnlyList<string> customSchemes)
    {
        // One folder per app: apps sharing a folder share web storage and must register identical schemes.
        var userDataFolder = AppDataDirectories.GetUserDataPath(Path.Combine("WebView2", AppDataDirectories.GetApplicationName()));
        Directory.CreateDirectory(userDataFolder);

        return await CoreWebView2Environment.CreateAsync(
            browserExecutableFolder: null,
            userDataFolder: userDataFolder,
            options: CreateOptions(customSchemes));
    }

    private static CoreWebView2EnvironmentOptions? CreateOptions(IReadOnlyList<string> customSchemes)
    {
        if (customSchemes.Count == 0)
            return null;

        // Secure, so a page on http://localhost doesn't treat the scheme's content as mixed.
        var registrations = customSchemes
            .Select(scheme => new CoreWebView2CustomSchemeRegistration(scheme) { HasAuthorityComponent = true, TreatAsSecure = true })
            .ToList();

        // The list goes through the constructor: without one, CustomSchemeRegistrations is null.
        return new CoreWebView2EnvironmentOptions(customSchemeRegistrations: registrations);
    }

    /// <summary>
    /// Gets whether the environment has been pre-warmed and is ready.
    /// </summary>
    public bool IsReady => _sharedEnvironment is not null;
}
