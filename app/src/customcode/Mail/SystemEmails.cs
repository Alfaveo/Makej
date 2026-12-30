namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Globalization;
using System.Net;

public static class SystemEmails
{
    static string Escape(string value) => WebUtility.HtmlEncode(value ?? "");

    static EmailContent Message(string title, string name, string body, string action, string url)
    {
        var greeting = string.IsNullOrWhiteSpace(name) ? "Hello," : $"Hello {name},";
        var text = $"{greeting}\n\n{body}\n\n{action}\n{url}";
        var html = $"<h1>{Escape(title)}</h1><p>{Escape(greeting)}</p><p>{Escape(body)}</p>";
        if (Uri.TryCreate(url, UriKind.Absolute, out var address) &&
            (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp))
            html += $"<p><a href=\"{Escape(address.AbsoluteUri)}\">{Escape(action)}</a></p>";
        return new EmailContent(title, html, text);
    }

    public static EmailContent UserCreated(UserCreatedEmailModel model)
    {
        var signIn = model.SignInMethod switch
        {
            UserSignInMethod.Google => "Use your Google account to sign in.",
            UserSignInMethod.Microsoft => "Use your Microsoft account to sign in.",
            _ => "Follow the separate password setup link to choose your first password."
        };
        return Message("Welcome to Makej.ai", model.DisplayName,
            $"Your account is ready. Your login is {model.Login}. {signIn}", "Open Makej.ai", model.ApplicationUrl);
    }

    public static EmailContent PasswordReset(PasswordResetEmailModel model)
    {
        var expires = model.ExpiresAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        return Message("Set your Makej.ai password", model.DisplayName,
            $"Use this one-time link to set the password for {model.Login}. It expires at {expires} UTC. If you did not request a reset, ignore this email.",
            "Set password", model.ResetUrl);
    }

    public static EmailContent AccessRequested(AccessRequestedEmailModel model) =>
        Message("Makej.ai access request", model.DisplayName,
            $"{model.RequesterName} ({model.RequesterEmail}) requested access through {model.ServiceLabel}.",
            "Review request", model.ReviewUrl);
}
