namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;
using MimeKit;

internal sealed class OutgoingEmailOverrideException : Exception
{
    public OutgoingEmailOverrideException(string message, Exception inner) : base(message, inner) { }
}

internal static class OutgoingEmailOverride
{

    public static string Address
    {
        get
        {
            if (!App.Features.OutgoingEmailOverride.IsEnabled)
                return "";

            var address = App.Features.OutgoingEmailOverride.Config.Email;
            if (string.IsNullOrWhiteSpace(address))
            {
                App.Log.Warning("Outgoing Email Override is enabled but its Email is empty - outgoing mail goes to its real recipients.");
                return "";
            }

            return address.Trim();
        }
    }

    public static bool MailboxHostAllowed(string host)
    {
        var h = (host ?? "").Trim().ToLowerInvariant();
        if (h == "localhost" || h == "127.0.0.1" || h == "::1") return true;
        if (string.Equals(Environment.GetEnvironmentVariable("JV_BLOCK_IMAP"), "true", StringComparison.OrdinalIgnoreCase)) return false;
        return Address == "";
    }

    public static void Apply(MimeMessage message)
    {
        var address = Address;
        if (message == null || address == "")
            return;

        MailboxAddress mailbox;
        try
        {
            mailbox = MailboxAddress.Parse(address);
        }
        catch (Exception ex)
        {
            throw new OutgoingEmailOverrideException(
                $"Outgoing Email Override: '{address}' is not a valid e-mail address. No message is sent while the override cannot be applied.", ex);
        }

        var original = string.Join(", ", message.To.Concat(message.Cc).Concat(message.Bcc).Select(a => a.ToString()));
        App.Log.Warning($"Outgoing Email Override: recipients rewritten to {address} (originally {(original == "" ? "(none)" : original)}), subject='{message.Subject}'");

        message.To.Clear();
        message.Cc.Clear();
        message.Bcc.Clear();
        message.To.Add(mailbox);
    }
}
