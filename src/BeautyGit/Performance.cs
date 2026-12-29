using System.Diagnostics;

namespace BeautyGit;

public sealed partial class MainPage
{
    // Only the UI context records completed reads/layouts. Retain no path,
    // command arguments or file content, and never write measurements to disk.
    sealed class PerformanceLog
    {
        public int Hits,Misses,Shared,Skipped,DetailHits,DetailMisses;
        public readonly Dictionary<string,Queue<double>> Samples=[];
        public void Record(string operation,long start)
        {
            double ms=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if(!Samples.TryGetValue(operation,out var times))Samples[operation]=times=new();
            if(times.Count>=100)times.Dequeue();
            times.Enqueue(ms);
        }
    }
    readonly PerformanceLog performance=new();
    long lastInput=Environment.TickCount64;
    bool Idle=>Environment.TickCount64-lastInput>=60000;

    Node PerformancePanel()
    {
        static string Ratio(int hits,int misses)=>hits+misses==0?"—":$"{100d*hits/(hits+misses):0}%";
        Node Stat(string title,string value)=>Box("line grow",T(title,"muted small"),T(value,"strong mono"));
        Node Row(string name,string count,string median,string p95,string slow,string max,bool heading=false)=>
            Box("line logLine "+(heading?"logHeading":"logEntry perfRow"),
                T(name,"grow"),T(count,"perfCell"),T(median,"perfCell"),T(p95,"perfCell"),
                T(slow,"perfCell"+(!heading&&slow!="0"?" perfSlow":"")),T(max,"perfCell"));
        Node Sample(KeyValuePair<string,Queue<double>> pair)
        {
            var ordered=pair.Value.Order().ToArray();
            string Ms(double value)=>$"{value:0.#} ms";
            return Row(pair.Key,ordered.Length.ToString(),
                Ms((ordered[(ordered.Length-1)/2]+ordered[ordered.Length/2])/2),
                Ms(ordered[(int)Math.Ceiling(.95*ordered.Length)-1]),
                ordered.Count(n=>n>=100).ToString(),Ms(ordered[^1]));
        }
        var stats=performance;
        return Box("column listGroup logContent",
            Box("line logToolbar",
                Stat("标签缓存命中",Ratio(stats.Hits,stats.Misses)),
                Stat("提交详情命中",Ratio(stats.DetailHits,stats.DetailMisses)),
                Stat("合并读取",stats.Shared.ToString()),
                Stat("跳过差异读取",stats.Skipped.ToString())),
            Box("column listGroup logTable",
                Row("操作","次数","中位数","P95","≥ 100 ms","最慢",true),
                ListBox("column scroll logList",stats.Samples.Select(Sample))));
    }
}
