using System.Collections.Generic;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
namespace AppNow.Platform.Packages.Makej.ai.Util;

    internal class SmtpMailer
    {
        public const int DefaultSmtpPort = 587;

        private readonly string smtpServer;
        private readonly int smtpPort;
        private readonly SecureSocketOptions security;
        private readonly string account;
        private readonly string password;
        private readonly string email;
        private readonly string fromName;

        private SmtpMailer(string smtpServer, int smtpPort, SecureSocketOptions security, string account, string password, string email, string fromName = null)
        {
            this.smtpServer = smtpServer;
            this.smtpPort = smtpPort;
            this.security = security;
            this.account = account;
            this.password = password;
            this.email = email;
            this.fromName = fromName;
        }

        public static string NotSetUpMessage => App.Translations.MailNotSetUp;

        public static bool IsConfigured(Tenant tenant) => tenant != null && (tenant.SmtpServer ?? "").Trim() != "" && FromOf(tenant).Contains('@');

        private static string FromOf(Tenant tenant)
        {
            var from = (tenant?.MailFromEmail ?? "").Trim();
            if (from.Contains('@')) return from;
            var login = (tenant?.SmtpLogin ?? "").Trim();
            return login.Contains('@') ? login : "";
        }

        public static SmtpMailer ForTenant(Tenant tenant)
        {
            if (!IsConfigured(tenant)) return null;
            var (host, portInServer) = HostPort(tenant.SmtpServer, 0);
            var port = tenant.SmtpPort is long p && p > 0 && p < 65536 ? (int)p : portInServer > 0 ? portInServer : DefaultSmtpPort;
            var name = (tenant.MailFromName ?? "").Trim();
            return new SmtpMailer(host, port, SecurityOf(tenant.SmtpSecurity), (tenant.SmtpLogin ?? "").Trim(), Secrets.Resolve(tenant.SmtpPassword),
                FromOf(tenant), name == "" ? (tenant.Name ?? "").Trim() : name);
        }

        public static SmtpMailer Require(Tenant tenant) => ForTenant(tenant) ?? throw new BusinessException(NotSetUpMessage);

        public static SmtpMailer OrWarn(Tenant tenant, string what)
        {
            var mailer = ForTenant(tenant);
            if (mailer == null) App.Log.Warning($"[Mail] {what}: not sent - mail is not set up for the company {tenant?.Code ?? "(none)"} (Settings › Modules › Mail).");
            return mailer;
        }

        private static SecureSocketOptions SecurityOf(SmtpSecurity s) =>
            s == SmtpSecurity.STARTTLS ? SecureSocketOptions.StartTls
            : s == SmtpSecurity.SSL ? SecureSocketOptions.SslOnConnect
            : s == SmtpSecurity.NONE ? SecureSocketOptions.None
            : SecureSocketOptions.Auto;

        public static SmtpMailer ForMailbox(Mailbox box)
        {
            if (box == null) return null;
            var (host, port) = HostPort(box.SmtpServer, 465);
            var address = (box.Email ?? "").Trim();
            var secret = Secrets.Resolve(box.Password);
            if (host == "" || !address.Contains('@') || string.IsNullOrEmpty(secret)) return null;
            if (!OutgoingEmailOverride.MailboxHostAllowed(host))
            {
                App.Log.Warning($"[Mailbox] {box.Name}: SMTP {host} is not used on this instance (Outgoing Email Override on, or JV_BLOCK_IMAP) - mail goes through the company's SMTP.");
                return null;
            }
            return new SmtpMailer(host, port, SecureSocketOptions.Auto, address, secret, address, string.IsNullOrWhiteSpace(box.Name) ? null : box.Name.Trim());
        }

        public static (string Host, int Port) HostPort(string value, int defaultPort)
        {
            var v = (value ?? "").Trim();
            var colon = v.LastIndexOf(':');
            if (colon > 0 && int.TryParse(v.Substring(colon + 1), out var port) && port > 0) return (v.Substring(0, colon).Trim(), port);
            return (v, defaultPort);
        }

        public string FromAddress => (email ?? "").Trim();

        public void SendHtmlEmail(string recipient, string subject, string htmlContent)
        {
            SendInternal(new[] { recipient }, subject, htmlContent, null, null, null, null, null, null);
        }

        public MimeMessage SendHtmlEmail(string recipient, string subject, string htmlContent, string replyTo, string cc, IEnumerable<(string Name, byte[] Content)> attachments,
            string messageId = null, string inReplyTo = null, IEnumerable<string> references = null)
        {

            var to = (recipient ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(a => a.Trim()).Where(a => a != "").ToList();
            if (to.Count == 0) to.Add(recipient);
            return SendInternal(to, subject, htmlContent, replyTo, cc, attachments, messageId, inReplyTo, references);
        }

        public void SendMassHtmlEmail(IEnumerable<string> recipients, string subject, string htmlContent)
        {
            SendInternal(recipients, subject, htmlContent, null, null, null, null, null, null);
        }

        public MimeMessage SendMassHtmlEmail(IEnumerable<string> recipients, string subject, string htmlContent, IEnumerable<(string Name, byte[] Content)> attachments, string replyTo = null, string cc = null)
        {
            return SendInternal(recipients, subject, htmlContent, replyTo, cc, attachments, null, null, null);
        }

        private MimeMessage SendInternal(IEnumerable<string> recipients, string subject, string htmlContent, string replyTo, string cc, IEnumerable<(string Name, byte[] Content)> attachments,
            string messageId, string inReplyTo, IEnumerable<string> references)
        {
            try
            {
                using (var client = new SmtpClient())
                {
                    var message = new MimeMessage();
                    var from = MailboxAddress.Parse(this.email);
                    if (!string.IsNullOrWhiteSpace(fromName)) from.Name = fromName;
                    message.From.Add(from);
                    foreach (var recipient in recipients)
                    {
                        message.To.Add(MailboxAddress.Parse(recipient));
                    }
                    if (!string.IsNullOrWhiteSpace(replyTo))
                    {
                        message.ReplyTo.Add(MailboxAddress.Parse(replyTo.Trim()));
                    }
                    foreach (var address in (cc ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (address.Trim().Contains("@")) message.Cc.Add(MailboxAddress.Parse(address.Trim()));
                    }
                    if (!string.IsNullOrWhiteSpace(messageId)) message.MessageId = messageId.Trim();
                    if (!string.IsNullOrWhiteSpace(inReplyTo)) message.InReplyTo = inReplyTo.Trim();
                    foreach (var id in references ?? new string[0])
                    {
                        if (!string.IsNullOrWhiteSpace(id)) message.References.Add(id.Trim());
                    }

                    message.Subject = subject;
                    var body = new BodyBuilder { HtmlBody = htmlContent };
                    foreach (var file in attachments ?? new List<(string Name, byte[] Content)>())
                    {
                        if (file.Content != null && file.Content.Length > 0) body.Attachments.Add(file.Name ?? "attachment", file.Content);
                    }
                    message.Body = body.ToMessageBody();

                    OutgoingEmailOverride.Apply(message);

                    client.Timeout = 60000;
                    client.Connect(smtpServer, smtpPort, security);

                    if (!string.IsNullOrEmpty(account)) client.Authenticate(new System.Net.NetworkCredential(account, password ?? ""));
                    client.Send(message);
                    client.Disconnect(true);
                    return message;
                }
            }
            catch (OutgoingEmailOverrideException)
            {
                throw;
            }
            catch (Exception e)
            {
                throw new Exception($"Could not send email [{smtpServer}:{smtpPort}, {account}]", e);
            }
        }
    }
