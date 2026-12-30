namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Linq;

public static class SupplierMessages
{
    public static CaseMessage Send(AppDatabase db, IBusinessContext ctx, Case c, Contact to, WorkItem task, string subject, string body)
    {
        if (c == null) throw new BusinessException("No project.");
        if (to == null || string.IsNullOrWhiteSpace(to.Email)) throw new BusinessException("Choose a supplier contact with an e-mail.");
        if (string.IsNullOrWhiteSpace(body)) throw new BusinessException("Write the message.");

        var mailer = Util.SmtpMailer.Require(Scope.TenantOf(db, c));
        var me = TenantContext.EmployeeOf(db, ctx);
        var msg = db.CaseMessageSet.Add(new CaseMessage
        {
            Case = c, Type = MessageType.SUPPLIER, Recipient = to, WorkItem = task, Subject = subject ?? "", Body = body,
            CreatedAt = DateTime.Now, SentBy = me?.Name ?? ctx?.User?.Name ?? "", SentByEmployee = me, ExternalId = "",
        });
        var from = mailer.FromAddress ?? "";
        var at = from.IndexOf('@');
        var domain = at > 0 ? from.Substring(at + 1) : "makej.local";
        var messageId = $"supplier.{Guid.NewGuid():N}@{domain}";
        var replyTo = ctx?.User?.Email;
        var html = AppTemplates.MasterTemplate.Render("<p>" + System.Net.WebUtility.HtmlEncode(body).Replace("\n", "<br>") + "</p>");
        try
        {
            mailer.SendHtmlEmail(to.Email.Trim(), string.IsNullOrWhiteSpace(subject) ? c.Name : subject, html, replyTo, null, null, messageId, null, null);
            msg.MailedAt = DateTime.Now; msg.MailedTo = to.Email.Trim();
        }
        catch (Exception ex)
        {
            App.Log.Warning($"[Supplier] {c.Name}: the mail to {to.Email} failed: {ex.Message}");
        }
        return msg;
    }
}
