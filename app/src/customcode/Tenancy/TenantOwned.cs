namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Linq;

public interface ITenantOwned
{
    System.Guid Id { get; }
    Tenant Tenant { get; set; }
}

public partial class Company : ITenantOwned { }
public partial class Product : ITenantOwned { }
public partial class Case : ITenantOwned { }
public partial class Invoice : ITenantOwned { }
public partial class Activity : ITenantOwned { }
public partial class CaseProcess : ITenantOwned { }
public partial class ProcessRule : ITenantOwned { }
public partial class CaseEvent : ITenantOwned { }

public static class TenantStamp
{
    public static BusinessUser OnCreate(TimeStamp stamp, AppDatabase db, IBusinessContext ctx)
    {
        if (stamp is ITenantOwned owned && owned.Tenant == null)
            owned.Tenant = Derive(owned) ?? TenantContext.Current(db, ctx)
                ?? throw new BusinessException($"{owned.GetType().Name}: the record belongs to no company (no tenant of its parent, nor of the user).");

        if (stamp is Employee person && person.Account == null && person.CurrentTenant == null && ctx?.User != null && !TenantContext.IsTechnical(ctx))
            person.CurrentTenant = TenantContext.Current(db, ctx);
        return ctx?.User;
    }

    public static Tenant Derive(ITenantOwned owned)
    {
        switch (owned)
        {
            case Activity a:
                return a.Case?.Tenant ?? a.Product?.Tenant ?? a.Company?.Tenant;
            case Case p:
                return p.Product?.Tenant ?? p.Company?.Tenant;
            case Product ap:
                return ap.Company?.Tenant;
            case Invoice i:
                return i.CompanyPay?.Tenant;
            case WorkItem item:
                return item.Case?.Tenant ?? item.Product?.Tenant ?? item.Company?.Tenant;
            case WorkItemShift sh:
                return sh.WorkItem?.Tenant;
            case WorkItemEvent we:
                return we.WorkItem?.Tenant;
            case WorkItemPersonal wp:
                return wp.WorkItem?.Tenant;
            case Milestone ms:
                return ms.Case?.Tenant;
            case Risk rk:
                return rk.Case?.Tenant;
            case ActionWeek aw:
                return aw.Case?.Tenant;
            case PlanUpdate pu:
                return pu.Case?.Tenant;
            case Meeting mt:
                return MeetingCases.First(mt)?.Tenant;
            case Proposal pr:
                return pr.Case?.Tenant ?? MeetingCases.TenantOf(pr.Meeting) ?? pr.PlanUpdate?.Tenant ?? pr.WorkItem?.Tenant ?? pr.Milestone?.Tenant;
            case Request rq:
                return rq.Case?.Tenant ?? rq.Project?.Tenant ?? rq.Product?.Tenant ?? rq.Company?.Tenant ?? rq.Mail?.Mailbox?.Tenant;
            case TriageProposal tp:
                return tp.Case?.Tenant ?? tp.Request?.Tenant ?? tp.WorkItem?.Tenant ?? tp.Product?.Tenant ?? tp.Company?.Tenant;
            case CaseDocument cd:
                return cd.Case?.Tenant ?? MeetingCases.TenantOf(cd.Meeting);
            case CaseEvent ev:
                return ev.Case?.Tenant;
            case ProductApproval pa:
                return pa.Case?.Tenant;
            case PersonalNote pn:
                return pn.Case?.Tenant;
            case TimeLogProposal tlp:
                return tlp.Activity?.Tenant ?? tlp.Run?.Tenant;
            case DocumentTemplate dt:
                return dt.Process?.Tenant;
            case ProcessRule pru:
                return pru.Template?.Tenant;
            case ProjectSource ps:
                return ps.DefaultProcess?.Tenant;
            case CaseProcess cp:
                return cp.BasedOn?.Tenant;
            case AiPrompt prompt:
                return prompt.Model?.Tenant;
            case AiCallLog call:
                return call.Case?.Tenant ?? call.Prompt?.Tenant ?? call.Model?.Tenant;
            default:
                return null;
        }
    }

}
public partial class Discipline : ITenantOwned { }
public partial class Holiday : ITenantOwned { }
public partial class WorkItemShift : ITenantOwned { }
public partial class PriorityLabel : ITenantOwned { }
public partial class Milestone : ITenantOwned { }
public partial class LoadCell : ITenantOwned { }
public partial class LoadRun : ITenantOwned { }
public partial class Risk : ITenantOwned { }
public partial class ActionWeek : ITenantOwned { }
public partial class Meeting : ITenantOwned { }
public partial class Proposal : ITenantOwned { }
public partial class DocumentTemplate : ITenantOwned { }
public partial class CaseDocument : ITenantOwned { }
public partial class Request : ITenantOwned { }

public partial class ProjectSource : ITenantOwned { }
public partial class ProductApproval : ITenantOwned { }
public partial class Mailbox : ITenantOwned { }
public partial class Role : ITenantOwned { }
public partial class PersonalNote : ITenantOwned { }
public partial class PersonalTag : ITenantOwned { }
public partial class WorkItemPersonal : ITenantOwned { }
public partial class TimeMonth : ITenantOwned { }
public partial class ApiToken : ITenantOwned { }
public partial class NumberSeries : ITenantOwned { }
public partial class TenantIntegration : ITenantOwned { }
