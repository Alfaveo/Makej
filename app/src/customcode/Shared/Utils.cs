namespace AppNow.Platform.Packages.Makej.ai;

using System.Globalization;

public static class Utils
{

    public static bool SendProjectApproval(AppDatabase db, Case project)
    {
        var link = PublicPortal.ApprovalUrl(db, project);

        var intro = string.IsNullOrWhiteSpace(project.BusinessSummary) ? "" : $"<div style=\"font-family: sans-serif; font-size: 14px; margin-bottom: 12px\">{BusinessSummary.MailHtml(project.BusinessSummary)}</div>";
        var body = intro + AppTemplates.ProjectApproval.Render(project)
            + "<br><div style=\"margin: 0 auto; text-align: center\">"
            + $"<a style=\"font-weight: bold; font-family: sans-serif; font-size: 16px; color: black; text-decoration: none\" href=\"{System.Net.WebUtility.HtmlEncode(link)}\">Approve or decline the estimate</a>"
            + $"<p style=\"font-family: sans-serif; font-size: 12px; color: #666;\">The link is valid {PublicPortal.ApprovalValidDays} days.</p></div>"
            + $"<p style=\"font-family: sans-serif; font-size: 12px; color: #666;\">The state and the conversation of the request: <a href=\"{System.Net.WebUtility.HtmlEncode(CustomerComms.RequestUrl(db, project))}\">your request page</a>.</p>";
        var template = AppTemplates.MasterTemplate.Render(body);
        var recipient = project.ApprovalContact?.Email;

        var mailer = string.IsNullOrWhiteSpace(recipient) ? null : Util.SmtpMailer.Require(Scope.TenantOf(db, project));

        db.CaseMessageSet.Add(new CaseMessage { Case = project, Subject = CustomerComms.SentForApproval, Body = $"<p>Estimate {project.EstimatedHours:0.##} h sent to {System.Net.WebUtility.HtmlEncode(project.ApprovalContact?.Email ?? "")} for approval (the approval link is in the e-mail).</p>", SentBy = "Makej", Type = MessageType.SUPPORT, CreatedAt = DateTime.Now, ExternalId = "" });
        if (mailer == null) return false;
        mailer.SendHtmlEmail(recipient, $"New project approval {project.Name}.", template);
        return true;
    }

    public static void SplitEstimate(Case project)
    {
        var total = Math.Max(0m, project.EstimatedHours);
        var dev = total / 1.6m;
        project.EstimatedHoursAnalysis = Math.Round(dev * 0.15m, 2);
        project.EstimatedHoursBugFixing = Math.Round(dev * 0.15m, 2);
        project.EstimatedHoursCommunication = Math.Round(dev * 0.1m, 2);
        project.EstimatedHoursTesting = Math.Round(dev * 0.2m, 2);
        project.EstimatedHoursDevelopment = total - project.EstimatedHoursAnalysis - project.EstimatedHoursBugFixing
            - project.EstimatedHoursCommunication - project.EstimatedHoursTesting;
    }

    public static int GetWeekNumber(DateTime Date)
    {
        Calendar cal = new CultureInfo("en-GB").Calendar;
        return cal.GetWeekOfYear(Date, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday);
    }

    public static decimal HoursThisWeek(IQueryable<Activity> activities, IBusinessContext ctx)
    {
        var user = ctx.User;
        var monday = DateTime.Today.AddDays(-(((int)DateTime.Today.DayOfWeek + 6) % 7));
        var nextMonday = monday.AddDays(7);
        return activities.Where(x => x.Employee.Account == user && x.DateStart >= monday && x.DateStart < nextMonday).Sum(x => x.Hours);
    }
}
