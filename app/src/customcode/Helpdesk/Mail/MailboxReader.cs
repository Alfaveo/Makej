namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit.Security;
using MimeKit;

public static class MailboxReader
{
    public const int DefaultImapPort = 993;

    public const int WindowDays = 14;
    public const int MaxPerRun = 200;
    public const long MaxMessageBytes = 40L * 1024 * 1024;
    public const int MaxBodyChars = 200000;
    public const int MaxAttachments = 20;
    public const int MaxAttachmentBytes = 15 * 1024 * 1024;

    public const int MinInlineBytes = 10 * 1024;

    public const int AlertAfterMinutes = 60;

    private static readonly ConcurrentDictionary<Guid, DateTime> LastAttempt = new ConcurrentDictionary<Guid, DateTime>();
    private static readonly object Running = new object();

    public static List<Mailbox> Readable(AppDatabase db) =>
        db.MailboxSet.Where(m => m.MailboxType == MailboxType.TICKET).ToList()
            .Where(m => !string.IsNullOrWhiteSpace(m.Server) && (m.Email ?? "").Contains('@') && !string.IsNullOrEmpty(m.Password)).ToList();

    public static string Poll(AppDatabase db, DateTime now, Mailbox only = null, bool force = false)
    {
        if (!Monitor.TryEnter(Running)) return "A mailbox check is running already - try again in a minute.";
        try
        {
            if (only != null)
            {
                if (only.MailboxType != MailboxType.TICKET) return $"{only.Name}: only helpdesk mailboxes (type {MailboxType.TICKET.Name}) are read.";
                if (!Readable(db).Any(m => m.Id == only.Id)) return $"{only.Name}: fill in Server (e.g. imap.seznam.cz), Email and Password first.";
            }

            var boxes = only != null ? new List<Mailbox> { only }
                : Readable(db).Where(m => m.Autoprocessing && TenantModules.On(m.Tenant, TenantModule.Helpdesk)).ToList();
            var results = new List<string>();
            foreach (var box in boxes)
            {
                var minutes = Math.Max(1, box.TimeIntervalCheckInMinutes);
                if (!force && LastAttempt.TryGetValue(box.Id, out var at) && (now - at).TotalMinutes < minutes - 0.5) continue;
                LastAttempt[box.Id] = now;
                results.Add($"{box.Name}: {Check(db, box, now)}");
            }
            var summary = results.Count > 0 ? string.Join(" | ", results) : boxes.Count == 0 ? "no helpdesk mailbox with Autoprocessing" : "nothing due";
            App.Log.Info("[Mailbox] " + summary);
            return summary;
        }
        finally
        {
            Monitor.Exit(Running);
        }
    }

    private static string Check(AppDatabase db, Mailbox box, DateTime now)
    {
        var (host, port) = Util.SmtpMailer.HostPort(box.Server, DefaultImapPort);
        if (!OutgoingEmailOverride.MailboxHostAllowed(host))
            return $"skipped - {host} is not read on this instance (Outgoing Email Override on, or JV_BLOCK_IMAP)";
        int added = 0, automatic = 0, known = 0, failed = 0;
        try
        {
            using (var client = Connect(box, host, port))
            {
                var inbox = client.Inbox;
                inbox.Open(FolderAccess.ReadWrite);
                var today = now.Date;
                var since = box.LastCheckedAt.HasValue ? Max(box.LastCheckedAt.Value.Date.AddDays(-2), today.AddDays(-WindowDays)) : today.AddDays(-1);

                var unseen = inbox.Search(SearchQuery.NotSeen.And(SearchQuery.DeliveredAfter(today.AddDays(-WindowDays))));
                var recent = inbox.Search(SearchQuery.DeliveredAfter(since));
                var uids = unseen.Concat(recent).Distinct().OrderBy(u => u.Id).ToList();
                if (uids.Count > MaxPerRun) uids = uids.Skip(uids.Count - MaxPerRun).ToList();
                if (uids.Count > 0)
                {
                    var summaries = inbox.Fetch(uids, new FetchRequest(MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.Flags | MessageSummaryItems.Size))
                        .OrderBy(s => s.UniqueId.Id).ToList();
                    string idOf(IMessageSummary s) => Norm(s.Envelope?.MessageId) ?? $"uid.{inbox.UidValidity}.{s.UniqueId.Id}@{host}";
                    var ids = summaries.Select(idOf).Distinct().ToList();
                    var stored = new HashSet<string>(db.MailCommunicationSet.Where(m => ids.Contains(m.MessageId)).Select(m => m.MessageId).ToList());
                    foreach (var s in summaries)
                    {
                        var id = idOf(s);
                        var seen = s.Flags.HasValue && s.Flags.Value.HasFlag(MessageFlags.Seen);
                        if (stored.Contains(id))
                        {
                            known++;
                            if (!seen) MarkSeen(inbox, s.UniqueId);
                            continue;
                        }
                        try
                        {
                            var tooLarge = (long)(s.Size ?? 0) > MaxMessageBytes;
                            var (_, skipped) = tooLarge ? StoreTooLarge(db, box, s, id, now) : Ingest(db, box, inbox.GetMessage(s.UniqueId), id, now);
                            stored.Add(id);
                            if (skipped == null) added++; else automatic++;
                            if (!seen) MarkSeen(inbox, s.UniqueId);
                        }
                        catch (Exception ex)
                        {
                            failed++;
                            App.Log.Error($"[Mailbox] {box.Name}: the message {id} could not be stored, it stays unread for the next run - {ex.Message}");
                        }
                    }
                }
                client.Disconnect(true);
            }
            box.LastCheckedAt = now;
            box.LastError = failed > 0 ? $"{now:d. M. HH:mm} {failed} message(s) could not be stored - see the log; they are tried again" : "";
            if (failed == 0) WorkItemInbox.Resolve(db, AlertKey(box), "the mailbox is read again");
            db.SaveChanges();
            return $"{added} new, {automatic} automatic (not routed), {known} known" + (failed > 0 ? $", {failed} failed" : "");
        }
        catch (Exception ex)
        {
            var why = Explain(ex, host, port);
            App.Log.Error($"[Mailbox] {box.Name} ({box.Email} at {host}:{port}): {why} - {ex.GetType().Name}: {ex.Message}");
            box.LastError = $"{now:d. M. HH:mm} {why}";
            if (!box.LastCheckedAt.HasValue || (now - box.LastCheckedAt.Value).TotalMinutes >= AlertAfterMinutes)
                WorkItemInbox.Raise(db, new WorkItemInbox.Spec
                {
                    Key = AlertKey(box),
                    Kind = WorkItemKind.MAILBOX_ERROR,
                    Reopen = true,
                    Tenant = box.Tenant,
                    Title = $"Mailbox {box.Name} cannot be read",
                    Body = $"{box.Email}: {why}. " + (box.LastCheckedAt.HasValue ? $"Last read {box.LastCheckedAt.Value:d. M. HH:mm}. " : "It has never been read. ")
                        + "Customers' mails wait in the mailbox and are read once it works again. Fix it in Manager > Mailboxes (Check now).",
                });
            db.SaveChanges();
            return "error: " + why;
        }
    }

    private static ImapClient Connect(Mailbox box, string host, int port)
    {
        var client = new ImapClient { Timeout = 60000 };
        try
        {
            client.Connect(host, port, port == DefaultImapPort ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.Auto);
            client.Authenticate((box.Email ?? "").Trim(), Secrets.Resolve(box.Password));
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static void MarkSeen(IMailFolder inbox, UniqueId uid) =>
        inbox.Store(uid, new StoreFlagsRequest(StoreAction.Add, MessageFlags.Seen) { Silent = true });

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    private static string AlertKey(Mailbox box) => "mailbox:" + box.Id;

    public static string Explain(Exception ex, string host, int port)
    {
        for (var e = ex; e != null; e = e.InnerException)
        {
            if (e is AuthenticationException)
                return "the login was refused - allow IMAP/SMTP access in the mailbox settings at Seznam (with two-factor login use an application password), or the password is wrong";
            if (e is SslHandshakeException)
                return $"the secure connection to {host}:{port} failed (port 993 expects SSL)";
            if (e is System.Net.Sockets.SocketException)
                return $"the server {host}:{port} cannot be reached";
            if (e is TimeoutException)
                return $"the server {host}:{port} did not answer in time";
            if (e is ImapCommandException || e is ImapProtocolException)
                return "the server refused a command: " + e.Message;
        }
        return ex.Message;
    }

    public static (MailCommunication Mail, string Skipped) Ingest(AppDatabase db, Mailbox box, MimeMessage msg, string messageId, DateTime now)
    {
        var id = Norm(messageId) ?? Norm(msg.MessageId) ?? $"makej-in.{Guid.NewGuid():N}@{box.Email}";
        var inbound = MailDirection.IN;
        var stored = db.MailCommunicationSet.Where(m => m.MessageId == id && m.MailDirection == inbound).ToList().FirstOrDefault();
        if (stored != null) return (stored, "duplicate");
        var from = msg.From.Mailboxes.FirstOrDefault();
        var address = (from?.Address ?? "").Trim();
        var skipped = WhyNotRouted(db, msg, address);
        var html = msg.HtmlBody;
        if (string.IsNullOrWhiteSpace(html)) html = TextHtml(msg.TextBody);
        html = CustomerComms.SafeHtml(html);
        if (html.Length > MaxBodyChars) html = html.Substring(0, MaxBodyChars) + "<p>[...] (the rest is in the mailbox)</p>";
        var mail = db.MailCommunicationSet.Add(new MailCommunication
        {
            Mailbox = box,
            MailDirection = MailDirection.IN,
            TaskStatus = skipped == null ? TaskStatus.NEW : TaskStatus.DONE,
            Sender = from == null ? "" : string.IsNullOrWhiteSpace(from.Name) ? address : $"{from.Name} <{address}>",
            To = Addresses(msg.To),
            Cc = Addresses(msg.Cc),
            Subject = (msg.Subject ?? "").Trim(),
            Message = html,
            MessageId = id,
            References = References(msg),
            ReceivedAt = msg.Date == DateTimeOffset.MinValue ? now : msg.Date.LocalDateTime,
        });
        var files = new List<(Attachment Row, byte[] Content)>();
        foreach (var (name, content) in Files(msg, id))
            files.Add((db.AttachmentSet.Add(new Attachment { Name = name, Communication = mail, SentBy = address, ExternalId = "mail:" + id }), content));
        db.SaveChanges();
        foreach (var (row, content) in files) row.File.AddRevision(row.Name, content);
        if (files.Count > 0) db.SaveChanges();
        App.Log.Info($"[Mailbox] {box.Name}: '{mail.Subject}' from {address}" + (files.Count > 0 ? $", {files.Count} file(s)" : "") + (skipped == null ? "" : $" - not routed: {skipped}"));
        return (mail, skipped);
    }

    private static (MailCommunication Mail, string Skipped) StoreTooLarge(AppDatabase db, Mailbox box, IMessageSummary s, string id, DateTime now)
    {
        var from = s.Envelope?.From?.Mailboxes.FirstOrDefault();
        var mail = db.MailCommunicationSet.Add(new MailCommunication
        {
            Mailbox = box,
            MailDirection = MailDirection.IN,
            TaskStatus = TaskStatus.NEW,
            Sender = from == null ? "" : string.IsNullOrWhiteSpace(from.Name) ? from.Address : $"{from.Name} <{from.Address}>",
            To = Addresses(s.Envelope?.To),
            Cc = Addresses(s.Envelope?.Cc),
            Subject = (s.Envelope?.Subject ?? "").Trim(),
            Message = $"<p>The message has {(s.Size ?? 0) / 1024 / 1024} MB - more than Makej takes. Open it in the mailbox {WebUtility.HtmlEncode(box.Email)}.</p>",
            MessageId = id,
            References = string.Join(" ", new[] { Norm(s.Envelope?.InReplyTo) }.Where(x => x != null)),
            ReceivedAt = s.Envelope?.Date?.LocalDateTime ?? now,
        });
        db.SaveChanges();
        App.Log.Warning($"[Mailbox] {box.Name}: '{mail.Subject}' has {s.Size} bytes - stored without the body.");
        return (mail, null);
    }

    public static string WhyNotRouted(AppDatabase db, MimeMessage msg, string address)
    {
        var a = (address ?? "").Trim().ToLowerInvariant();
        if (a == "") return "no sender";
        if (OwnAddresses(db).Contains(a)) return "our own address";
        var local = a.Split('@')[0];
        if (Regex.IsMatch(local, @"^(mailer-daemon|postmaster|no-?reply|do-?not-?reply|bounces?)$")) return "automatic sender " + local;
        var auto = (msg.Headers["Auto-Submitted"] ?? "").Trim();
        if (auto != "" && !auto.Equals("no", StringComparison.OrdinalIgnoreCase)) return "auto-submitted (" + auto + ")";
        var precedence = (msg.Headers["Precedence"] ?? "").Trim().ToLowerInvariant();
        if (precedence == "bulk" || precedence == "junk" || precedence == "list" || precedence == "auto_reply") return "precedence " + precedence;
        if (msg.Headers.Contains("X-Autoreply") || msg.Headers.Contains("X-Autorespond")) return "auto-reply";
        if (msg.Body != null && msg.Body.ContentType.IsMimeType("multipart", "report")) return "delivery report";
        if (msg.Headers.Contains("List-Id")) return "mailing list";
        return null;
    }

    public static HashSet<string> OwnAddresses(AppDatabase db)
    {
        var own = db.MailboxSet.Select(m => m.Email).ToList().Select(e => (e ?? "").Trim().ToLowerInvariant()).Where(e => e.Contains('@')).ToList();
        foreach (var t in db.TenantSet.Select(t => new { t.MailFromEmail, t.SmtpLogin }).ToList())
        {
            own.Add((t.MailFromEmail ?? "").Trim().ToLowerInvariant());
            own.Add((t.SmtpLogin ?? "").Trim().ToLowerInvariant());
        }
        return new HashSet<string>(own.Where(e => e.Contains('@')));
    }

    public static List<(string Name, byte[] Content)> Files(MimeMessage msg, string id)
    {
        var list = new List<(string Name, byte[] Content)>();
        foreach (var part in msg.BodyParts)
        {
            if (list.Count >= MaxAttachments) { App.Log.Warning($"[Mailbox] {id}: more than {MaxAttachments} files, the rest stays in the mailbox."); break; }
            string name;
            byte[] content;
            using (var ms = new MemoryStream())
            {
                if (part is MessagePart mp && mp.Message != null)
                {
                    name = (part.ContentDisposition?.FileName ?? mp.Message.Subject ?? "message").Trim();
                    if (!name.EndsWith(".eml", StringComparison.OrdinalIgnoreCase)) name += ".eml";
                    mp.Message.WriteTo(ms);
                }
                else if (part is MimePart mime)
                {
                    if (mime.Content == null) continue;
                    name = (mime.FileName ?? "").Trim();
                    if (name == "" && !mime.IsAttachment) continue;
                    if (name == "") name = "attachment";
                    mime.Content.DecodeTo(ms);
                    if (!mime.IsAttachment && ms.Length < MinInlineBytes) continue;
                }
                else continue;
                content = ms.ToArray();
            }
            if (content.Length == 0) continue;
            if (content.Length > MaxAttachmentBytes) { App.Log.Warning($"[Mailbox] {id}: {name} has {content.Length / 1024 / 1024} MB, it stays in the mailbox."); continue; }
            list.Add((name, content));
        }
        return list;
    }

    public static string Norm(string id)
    {
        var v = (id ?? "").Trim().Trim('<', '>').Trim();
        return v == "" ? null : v;
    }

    public static List<string> Ids(string value) =>
        Regex.Split(value ?? "", @"[\s,]+").Select(Norm).Where(x => x != null).Distinct().ToList();

    public static string References(MimeMessage msg)
    {
        var ids = new List<string>();
        var reply = Norm(msg.InReplyTo);
        if (reply != null) ids.Add(reply);
        ids.AddRange(msg.References.Select(Norm).Where(x => x != null).Reverse());
        return string.Join(" ", ids.Distinct().Take(20));
    }

    private static string Addresses(InternetAddressList list) =>
        list == null ? "" : string.Join(", ", list.Mailboxes.Select(m => string.IsNullOrWhiteSpace(m.Name) ? m.Address : $"{m.Name} <{m.Address}>"));

    private static string TextHtml(string text) =>
        "<p>" + WebUtility.HtmlEncode((text ?? "").Replace("\r", "")).Replace("\n", "<br>") + "</p>";

    public static void AppendToSent(Mailbox box, MimeMessage message)
    {
        if (box == null || message == null || string.IsNullOrWhiteSpace(box.Server) || string.IsNullOrEmpty(box.Password)) return;
        var (host, port) = Util.SmtpMailer.HostPort(box.Server, DefaultImapPort);
        if (!OutgoingEmailOverride.MailboxHostAllowed(host)) return;
        try
        {
            using (var client = Connect(box, host, port))
            {
                var sent = SentFolder(client);
                if (sent == null)
                {
                    App.Log.Warning($"[Mailbox] {box.Name}: no Sent folder found, the copy of '{message.Subject}' is not filed.");
                    return;
                }
                if (!string.IsNullOrEmpty(message.MessageId))
                {
                    sent.Open(FolderAccess.ReadOnly);
                    if (sent.Search(SearchQuery.HeaderContains("Message-Id", message.MessageId)).Count > 0) return;
                }
                sent.Append(message, MessageFlags.Seen);
                client.Disconnect(true);
            }
        }
        catch (Exception ex)
        {
            App.Log.Warning($"[Mailbox] {box.Name}: the copy of '{message.Subject}' in Sent failed - {Explain(ex, host, port)}");
        }
    }

    private static readonly string[] SentNames = { "Sent", "Sent Items", "Sent Messages", "Sent Mail" };

    public static IMailFolder SentFolder(ImapClient client)
    {
        if (client.Capabilities.HasFlag(ImapCapabilities.SpecialUse))
        {
            try
            {
                var special = client.GetFolder(SpecialFolder.Sent);
                if (special != null) return special;
            }
            catch (Exception) { }
        }
        var roots = new List<IMailFolder>();
        if (client.PersonalNamespaces.Count > 0) roots.Add(client.GetFolder(client.PersonalNamespaces[0]));
        roots.Add(client.Inbox);
        foreach (var root in roots)
        {
            try
            {
                var match = root.GetSubfolders(false).FirstOrDefault(f => SentNames.Contains(f.Name, StringComparer.OrdinalIgnoreCase));
                if (match != null) return match;
            }
            catch (Exception) { }
        }
        return null;
    }

    public static string CheckNow(AppDatabase db, IBusinessContext ctx, Mailbox box)
    {
        if (box == null) throw new BusinessException("No mailbox.");
        if (!Access.IsManager(db, ctx) && !TenantContext.IsTechnical(ctx)) throw new BusinessException("Only a manager checks the mailbox.");
        return Poll(db, DateTime.Now, box, force: true);
    }

    public static string SendTest(AppDatabase db, IBusinessContext ctx, Mailbox box)
    {
        if (box == null) throw new BusinessException("No mailbox.");
        if (!Access.IsManager(db, ctx) && !TenantContext.IsTechnical(ctx)) throw new BusinessException("Only a manager sends a test mail.");
        var to = (ctx?.User?.Email ?? "").Trim();
        if (!to.Contains('@')) throw new BusinessException("Your account has no e-mail to send the test to.");
        var mailer = Util.SmtpMailer.ForMailbox(box);
        if (mailer == null) throw new BusinessException("Fill in SMTP server (e.g. smtp.seznam.cz), Email and Password first (on a test instance only a server on this machine is used).");
        try
        {
            var sent = mailer.SendHtmlEmail(to, $"Makej test mail from {box.Email}", $"<p>This is a test mail from the helpdesk mailbox {WebUtility.HtmlEncode(box.Email)} sent by Makej at {DateTime.Now:d. M. yyyy HH:mm}.</p>",
                null, null, null);
            AppendToSent(box, sent);
            return $"Sent from {box.Email} to {to}.";
        }
        catch (Exception ex)
        {
            var (host, port) = Util.SmtpMailer.HostPort(box.SmtpServer, 465);
            return $"The test mail failed: {Explain(ex, host, port)}";
        }
    }
}
