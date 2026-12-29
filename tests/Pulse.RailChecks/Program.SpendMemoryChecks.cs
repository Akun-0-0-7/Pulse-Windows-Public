using System.IO;
using Pulse.Core;
using Pulse.Desktop;

internal static partial class Program
{
    private static void SpendMemoryChecks(PulseApp app)
    {
        var config=app.Engine.Config;
        var originalRecap=config.RecapAlerts;
        var recapPath=Path.Combine(app.Storage.Root,"recap-alert-memory.json");
        var originalRecapFile=File.Exists(recapPath)?File.ReadAllBytes(recapPath):null;
        var originalEnabled=config.SpendEnabled;var originalSources=config.EnabledSpendSources;
        var originalLocal=Field<SpendReport?>(app,"localSpend");var originalTime=Field<DateTime>(app,"spendFileTime");
        var originalSettings=Field<SettingsWindow?>(app,"settings");
        var path=Path.Combine(app.Storage.Root,"spend-cache.json");
        var originalFile=File.Exists(path)?File.ReadAllBytes(path):null;
        var settings=new SettingsWindow(app);
        try
        {
            SetField(app,"settings",settings);
            config.SpendEnabled=true;config.EnabledSpendSources=[];
            settings.Navigate("reports");
            var completed=app.ScanSpendAsync().GetAwaiter().GetResult();
            if(completed is null||!ReferenceEquals(completed,app.LocalSpend)||!ReferenceEquals(completed,Field<SpendReport?>(settings,"spendReport")))
                throw new Exception("A completed scan must share one report instance between the caller, app and settings.");
            if(!ReferenceEquals(app.LocalSpend,app.LocalSpend))throw new Exception("An unchanged cache was loaded again.");

            var replacement=new SpendReport{Records=[new("codex","memory-fixture",new DateTimeOffset(new DateTime(2026,12,31,23,59,0,DateTimeKind.Local)),"fixture-model",Input:123,Output:45,EstimatedCost:.25m)],Notes=["fixture-note"]};
            app.Storage.Save("spend-cache.json",replacement);
            File.SetLastWriteTimeUtc(path,Field<DateTime>(app,"spendFileTime").AddSeconds(2));
            var loaded=app.LocalSpend;
            if(loaded is null||ReferenceEquals(loaded,completed)||loaded.TotalTokens!=168||loaded.EstimatedCost!=.25m||loaded.Records.Single()!=replacement.Records.Single()||!loaded.Notes.SequenceEqual(replacement.Notes))
                throw new Exception("External cache replacement did not invalidate the report or preserve all records.");
            settings.Navigate("spend");
            if(!ReferenceEquals(loaded,Field<SpendReport?>(settings,"spendReport")))
                throw new Exception("Settings loaded a second report instead of using the app's refreshed cache.");

            File.SetLastWriteTimeUtc(path,Field<DateTime>(app,"spendFileTime").AddSeconds(2));
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None))
            {
                if(app.LocalSpend is not null)throw new Exception("A temporarily locked replacement should not return stale cached data.");
            }
            settings.Navigate("spend");
            var recovered=app.LocalSpend;
            if(recovered?.TotalTokens!=168||!ReferenceEquals(recovered,Field<SpendReport?>(settings,"spendReport")))
                throw new Exception("An unchanged cache must be retried and shared after a temporary read failure.");

            var first=new DateTime(2027,1,1);
            bool Mark(DateTime date)=>(bool)typeof(PulseApp).GetMethod("TryMarkMonthlyRecap",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(app,[date])!;
            File.Delete(recapPath);
            config.RecapAlerts=false;
            if(Mark(first))throw new Exception("Disabled recap triggered a reminder.");
            config.RecapAlerts=true;
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None))
            {
                if(Mark(first.AddDays(1))||Mark(first.AddMonths(1)))throw new Exception("Recap ignored its date or missing records.");
                if(!Mark(first)||Mark(first))throw new Exception("Recap must reuse the loaded December report exactly once in January.");
                if(!ReferenceEquals(recovered,app.LocalSpend))throw new Exception("Recap replaced the cached report.");
            }
            Console.WriteLine("PASS: monthly recap reuses a locked report, checks local month across years and reminds once.");
            File.Delete(path);
            if(app.LocalSpend is not null)throw new Exception("Removing the external cache retained the prior report.");
            app.Storage.Save("spend-cache.json",replacement);
            _=app.LocalSpend;settings.Navigate("spend");
            config.SpendEnabled=false;app.Save();
            if(Field<SpendReport?>(app,"localSpend") is not null||Field<SpendReport?>(settings,"spendReport") is not null)
                throw new Exception("Disabling spend collection retained a cached report.");
            settings.Navigate("spend");settings.ApplySpendReport(replacement);
            if(app.LocalSpend is not null||Field<SpendReport?>(app,"localSpend") is not null||Field<SpendReport?>(settings,"spendReport") is not null||Field<DateTime>(app,"spendFileTime")!=DateTime.MinValue)
                throw new Exception("A disabled page or late scan result reloaded or retained spend data.");
            if(app.ScanSpendAsync().GetAwaiter().GetResult() is not null)throw new Exception("A disabled scan returned a report.");

            config.SpendEnabled=true;
            var reenabled=app.LocalSpend;
            if(reenabled?.TotalTokens!=168)throw new Exception("Re-enabling spend collection failed to reload its preserved cache.");
            settings.Navigate("spend");
            if(!ReferenceEquals(reenabled,Field<SpendReport?>(settings,"spendReport")))throw new Exception("Re-enabled settings duplicated the report.");
            Console.WriteLine("PASS: shared completed spend report, external cache replacement/deletion, retry after a temporary read failure, intact records, disabled reference release and late-result rejection, and re-enable reload.");
        }
        finally
        {
            config.RecapAlerts=originalRecap;
            if(originalRecapFile is null)File.Delete(recapPath);else File.WriteAllBytes(recapPath,originalRecapFile);
            settings.Close();config.SpendEnabled=originalEnabled;config.EnabledSpendSources=originalSources;
            if(originalFile is null)File.Delete(path);else File.WriteAllBytes(path,originalFile);
            typeof(PulseApp).GetField("settings",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.SetValue(app,originalSettings);
            typeof(PulseApp).GetField("localSpend",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.SetValue(app,originalLocal);
            SetField(app,"spendFileTime",originalTime);
        }
    }
}
