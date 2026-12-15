using System.Text.Json.Serialization;
using Freefall.Core.Localization;

namespace Freefall.Core;

public static class BrainLaunch
{
    public sealed record ProviderInfo(
        string Name,
        string Vendor,
        string? KeyAccount,
        string DefaultModel,
        string KeyHint
    )
    {
        public bool Scripted => Vendor == "fake";
    }

    public sealed record InstallInfo(
        [property: JsonPropertyName("python")] string? Python = null,
        [property: JsonPropertyName("root")] string? Root = null
    );

    public sealed record LaunchCommand(string Executable, string[] Arguments);

    public static readonly IReadOnlyList<ProviderInfo> Providers =
    [
        new("OpenRouter", "openrouter", "OPENROUTER_API_KEY", "google/gemini-3.1-flash-lite",
            "One key for many models: openrouter.ai/keys"),
        new("OpenAI", "openai", "OPENAI_API_KEY", "gpt-6-luna",
            "platform.openai.com/api-keys"),
        new("Anthropic", "anthropic", "ANTHROPIC_API_KEY", "claude-haiku-5-5",
            "console.anthropic.com/settings/keys"),
        new("Gemini", "gemini", "GEMINI_API_KEY", "gemini-3.1-flash-lite",
            "aistudio.google.com/apikey"),
        new("Local", "ollama", null, "qwen2.5vl:7b",
            "Runs on this PC with Ollama, no key needed"),
        new("Demo", "fake", null, "demo",
            "A scripted model for a first look: no key, no network"),
    ];

    public static IReadOnlyList<string> KeyAccounts =>
        Providers.Where(p => p.KeyAccount is not null).Select(p => p.KeyAccount!).ToList();

    public static ProviderInfo Provider(string name) =>
        Providers.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? Providers[0];

    public static string Spec(string providerName, string model)
    {
        var p = Provider(providerName);
        var m = model.Trim();
        return $"{p.Vendor}:{(m.Length == 0 ? p.DefaultModel : m)}";
    }

    public static InputMode EffectiveMode(InputMode requested, string providerName, bool driveConsent)
    {
        if (Provider(providerName).Scripted)
        {
            return InputMode.DryRun;
        }
        if (requested == InputMode.Drive && !driveConsent)
        {
            return InputMode.Background;
        }
        return requested;
    }

    public static (string Host, int Port)? LocalEndpoint(string urlString)
    {
        if (!Uri.TryCreate(urlString, UriKind.Absolute, out var uri))
        {
            return null;
        }
        var host = uri.Host.ToLowerInvariant();
        if (host is not ("127.0.0.1" or "localhost" or "::1"))
        {
            return null;
        }
        return (host == "localhost" ? "127.0.0.1" : host, uri.IsDefaultPort ? 8765 : uri.Port);
    }

    public static string? FindRepoRoot(string baseDirectory, Func<string, bool> exists)
    {
        var dir = new DirectoryInfo(baseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        for (var i = 0; i < 10 && dir is not null; i++)
        {
            if (exists(Path.Combine(dir.FullName, "pyproject.toml")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        return null;
    }

    public static LaunchCommand ResolveCommand(
        InstallInfo? install,
        string baseDirectory,
        IEnumerable<string> uvCandidates,
        string host,
        int port,
        string providerSpec,
        Func<string, bool> exists)
    {
        string[] serveArgs = ["-m", "freefall.cli", "serve", "--host", host, "--port", port.ToString(), "--provider", providerSpec];
        var nearRoot = FindRepoRoot(baseDirectory, exists);
        var roots = new[] { install?.Root, nearRoot }
            .Where(r => !string.IsNullOrWhiteSpace(r) && exists(Path.Combine(r!, "pyproject.toml")))
            .Select(r => r!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var pythonCandidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(install?.Python))
        {
            pythonCandidates.Add(install.Python!);
        }
        foreach (var root in roots)
        {
            pythonCandidates.Add(Path.Combine(root, ".venv", "Scripts", "python.exe"));
            pythonCandidates.Add(Path.Combine(root, ".venv", "bin", "python"));
        }

        var py = pythonCandidates.FirstOrDefault(exists);
        if (py is not null)
        {
            return new LaunchCommand(py, serveArgs);
        }

        var foundRoot = roots.FirstOrDefault();
        if (foundRoot is not null)
        {
            var uv = uvCandidates.FirstOrDefault(exists);
            if (uv is not null)
            {
                return new LaunchCommand(uv, ["run", "--quiet", "--project", foundRoot, "python", .. serveArgs]);
            }
        }

        throw new InvalidOperationException(NotInstalledMessage);
    }

    public const string NotInstalledMessage =
        "Freefall could not find its brain. In the Freefall folder, run: pwsh -File scripts/install.ps1";

    public static string NotInstalledMessageFor(ResolvedLanguage lang) =>
        LocalizationCatalog.Get(lang, "Brain.NotInstalled");

    public static string ExplainLogTail(string logTail, int port) =>
        ExplainLogTail(logTail, port, ResolvedLanguage.En);

    public static string ExplainLogTail(string logTail, int port, ResolvedLanguage lang)
    {
        if (logTail.Contains("No module named", StringComparison.Ordinal)
            || logTail.Contains("ModuleNotFoundError", StringComparison.Ordinal))
        {
            return LocalizationCatalog.Get(lang, "Brain.ErrPythonIncomplete");
        }
        if (logTail.Contains("already in use", StringComparison.OrdinalIgnoreCase)
            || logTail.Contains("Address already in use", StringComparison.OrdinalIgnoreCase)
            || logTail.Contains("Errno 48", StringComparison.Ordinal)
            || logTail.Contains("10048", StringComparison.Ordinal)
            || logTail.Contains("Only one usage of each socket address", StringComparison.OrdinalIgnoreCase))
        {
            return LocalizationCatalog.Format(lang, "Brain.ErrPortTaken", port);
        }
        if (logTail.Contains("must be private", StringComparison.Ordinal))
        {
            return LocalizationCatalog.Get(lang, "Brain.ErrFolderPerms");
        }
        if (logTail.Contains("requires a different Python", StringComparison.Ordinal)
            || logTail.Contains("SyntaxError", StringComparison.Ordinal))
        {
            return LocalizationCatalog.Get(lang, "Brain.ErrPythonVersion");
        }
        var last = logTail.Split('\n')
            .Select(l => l.Trim())
            .LastOrDefault(l => l.Length > 0);
        if (!string.IsNullOrEmpty(last))
        {
            return LocalizationCatalog.Format(lang, "Brain.ErrStopped", last.Length > 160 ? last[..160] : last);
        }
        return LocalizationCatalog.Get(lang, "Brain.ErrNotStarted");
    }
}
