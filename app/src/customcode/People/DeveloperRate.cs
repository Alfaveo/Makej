namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Collections.Generic;
using System.Linq;

public static class DeveloperRate
{
    public const decimal MonthHours = 140m;
    static string L(string en, string cs) => MeetingFlow.L(en, cs);

    public static bool HasRate(TenantMembership m) => m != null && m.Rate > 0m;
    public static bool IsMonthly(TenantMembership m) => HasRate(m) && m.RateMonthly;

    public static decimal HourlyOf(TenantMembership m) => !HasRate(m) ? 0m : m.RateMonthly ? m.Rate / MonthHours : m.Rate;

    public static Employee PersonOf(AppDatabase db, TenantMembership m)
    {
        var user = m?.User;
        return user == null ? null : db.EmployeeSet.FirstOrDefault(e => e.Account == user);
    }

    public static TenantMembership MembershipOf(AppDatabase db, Employee person, Tenant tenant)
    {
        var user = person?.Account;
        if (user == null || tenant == null) return null;
        var id = tenant.Id;
        return db.TenantMembershipSet.Where(m => m.Tenant.Id == id && m.User == user).ToList()
            .OrderByDescending(m => m.Active).ThenByDescending(m => m.Rate > 0m).FirstOrDefault();
    }

    public static List<TenantMembership> MembershipsOf(AppDatabase db, Employee person)
    {
        var user = person?.Account;
        if (user == null) return new List<TenantMembership>();
        return db.TenantMembershipSet.Where(m => m.User == user).ToList()
            .Where(m => m.Tenant != null).OrderBy(m => m.Tenant.Code).ToList();
    }

    public static Company PayerOf(AppDatabase db, TenantMembership m)
    {
        if (m == null) return null;
        if (m.Payer != null) return m.Payer;
        var tenant = m.Tenant;
        var own = Scope.TenantCompanies(db, tenant, db.CompanySet).Where(c => c.ServiceProvider)
            .ToList().OrderBy(c => c.Name).ToList();
        var ico = (tenant?.IdentificationNumber ?? "").Trim();
        var byIco = ico == "" ? null : own.FirstOrDefault(c => (c.ICO ?? "").Trim() == ico);
        if (byIco != null) return byIco;
        if (own.Count > 1) App.Log.Warning($"[Rate] {m.Name}: no payer set and {tenant?.Code} has {own.Count} own companies - {own[0].Name} pays; set Payer on the member.");
        return own.FirstOrDefault();
    }

    public static void Stamp(AppDatabase db, Activity activity)
    {
        if (activity?.Employee == null || activity.EmployeeInvoiced) return;
        var m = MembershipOf(db, activity.Employee, activity.Tenant ?? activity.Case?.Tenant);
        activity.CostRate = HourlyOf(m);
        activity.CostCurrency = m?.RateCurrency ?? Currency.CZK;
    }

    public static TenantMembership Set(AppDatabase db, TenantMembership m, bool monthly, decimal amount, Currency currency, DateTime validFrom, Company payer)
    {
        if (m == null) throw new BusinessException("No member.");
        if (amount <= 0m) throw new BusinessException(monthly ? "Enter the monthly amount." : "Enter the hourly rate.");
        var from = validFrom.Date;
        if (from > DateTime.Today) throw new BusinessException("Set the rate on the day it starts (a rate cannot start in the future).");
        if (payer != null && !payer.ServiceProvider) throw new BusinessException($"{payer.Name} is not an own company (Service provider) - it cannot pay the person.");
        var was = HasRate(m) ? Describe(db, m) : null;
        m.Rate = amount;
        m.RateMonthly = monthly;
        m.RateCurrency = currency ?? m.RateCurrency ?? Currency.CZK;
        m.RateValidFrom = from;
        if (payer != null) m.Payer = payer;
        var person = PersonOf(db, m);
        var moved = 0;
        if (person != null && m.Tenant != null)
        {
            var tenant = m.Tenant;
            foreach (var a in db.ActivitySet.Where(a => a.Employee == person && !a.EmployeeInvoiced && a.DateStart >= from
                && a.Tenant == tenant).ToList())
            {
                Stamp(db, a);
                moved++;
            }
        }
        App.Log.Info($"[Rate] {m.Name} in {m.Tenant?.Code}: {Describe(db, m)}{(was != null ? $" (was {was})" : "")}; {moved} unpaid activit{(moved == 1 ? "y" : "ies")} re-priced.");
        return m;
    }

    public static string Describe(AppDatabase db, TenantMembership m)
    {
        if (!HasRate(m)) return "no rate";
        var since = m.RateValidFrom.HasValue ? $" {"since"} {Lang.Date(m.RateValidFrom.Value)}" : "";
        return $"{m.Rate:0.##} {m.RateCurrency?.Code}{(m.RateMonthly ? " a month" : "/h")}{since}, {"paid by"} {PayerOf(db, m)?.Name ?? "?"}";
    }

    public static string Describe(AppDatabase db, Employee person)
    {
        var rates = MembershipsOf(db, person).Where(m => m.Active || HasRate(m)).ToList();
        if (person?.Account == null) return App.Translations.EmployeeNoAccount;
        if (rates.Count == 0) return App.Translations.EmployeeNoMembership;
        var text = string.Join("; ", rates.Select(m => $"{m.Tenant.Code}: {Describe(db, m)}"));
        return rates.Any(m => m.Active && !HasRate(m))
            ? text.TrimEnd('.') + ". Without a rate the time costs 0 and there is no monthly statement - set the rate (Settings > Users and roles)."
            : text.TrimEnd('.') + ".";
    }

    public static decimal RateIn(AppDatabase db, Employee person, Tenant tenant) { var m = MembershipOf(db, person, tenant); return m == null ? 0m : m.Rate; }
    public static bool MonthlyIn(AppDatabase db, Employee person, Tenant tenant) => IsMonthly(MembershipOf(db, person, tenant));
    public static string CurrencyIn(AppDatabase db, Employee person, Tenant tenant) { var m = MembershipOf(db, person, tenant); return m == null || m.RateCurrency == null ? "CZK" : m.RateCurrency.Code; }

    public static decimal CostOf(Activity activity) => activity == null ? 0m : activity.Hours * activity.CostRate;
}
