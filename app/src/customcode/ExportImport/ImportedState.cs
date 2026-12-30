namespace AppNow.Platform.Packages.Makej.ai;

using System;
using System.Runtime.CompilerServices;

public static class StateImport
{

    private static readonly ConditionalWeakTable<object, object> marked = new ConditionalWeakTable<object, object>();
    private static readonly object Mark = new object();

    public static bool Has(object entity) => entity != null && marked.TryGetValue(entity, out _);

    internal static bool Set<T>(object entity, T state, T current, Action<T> set) where T : class
    {
        if (state == null || ReferenceEquals(state, current)) return true;
        marked.AddOrUpdate(entity, Mark);
        try
        {
            set(state);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException || ex is BusinessException)
        {
            App.Log.Warning($"[StateImport] {entity.GetType().Name}: state refused: {(ex.InnerException ?? ex).Message}");
            return false;
        }
    }
}

public partial class Case
{
    internal bool ImportState(CaseStatus state) => StateImport.Set(this, state, Status, v => Status = v);
}

public partial class Company
{
    internal bool ImportState(CompanyStatus state) => StateImport.Set(this, state, CompanyStatus, v => CompanyStatus = v);
}

public partial class Employee
{
    internal bool ImportState(EmployeeStatus state) => StateImport.Set(this, state, Status, v => Status = v);
}
