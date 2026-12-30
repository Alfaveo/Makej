namespace AppNow.Platform.Packages.Makej.ai;

using System;

public static class Secrets
{
    public const string EnvPrefix = "env:";
    public const string FeaturePrefix = "feature:";

    public const string AiGateway = "feature:AiGateway";

    public static string Resolve(string stored)
    {
        var v = (stored ?? "").Trim();
        if (IsEnvReference(v)) return Environment.GetEnvironmentVariable(v.Substring(EnvPrefix.Length).Trim()) ?? "";
        if (IsFeatureReference(v)) return FeatureValue(v.Substring(FeaturePrefix.Length).Trim());
        return stored ?? "";
    }

    static string FeatureValue(string name)
    {
        if (string.Equals(name, "AiGateway", StringComparison.OrdinalIgnoreCase))
            return App.Features.AiGateway.IsEnabled ? (App.Features.AiGateway.Config.ApiKey ?? "").Trim() : "";
        if (string.Equals(name, "FakeSmtp", StringComparison.OrdinalIgnoreCase))
            return App.Features.FakeSmtp.IsEnabled ? (App.Features.FakeSmtp.Config.Password ?? "").Trim() : "";
        return "";
    }

    public static bool IsFeatureReference(string stored) => (stored ?? "").Trim().StartsWith(FeaturePrefix, StringComparison.OrdinalIgnoreCase);

    public static bool IsReference(string stored) => IsEnvReference(stored) || IsFeatureReference(stored);

    public static bool IsEnvReference(string stored) => (stored ?? "").Trim().StartsWith(EnvPrefix, StringComparison.OrdinalIgnoreCase);

    public static string Exported(string stored) => IsReference(stored) ? stored.Trim() : null;

    public static string Masked(string stored) =>
        string.IsNullOrWhiteSpace(stored) ? "" : IsReference(stored) ? stored.Trim() : "********";
}
