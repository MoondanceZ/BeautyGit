using System.Globalization;
using System.Runtime.CompilerServices;

namespace BeautyGit;

public sealed partial class MainPage
{
    // A snapshot's lists are immutable. Don't regroup every file on each scroll or resize.
    static readonly ConditionalWeakTable<Array,Dictionary<string,string>> FileNames=new();
    static Dictionary<string,string> WorkLabels(Change[] files)=>
        FileNames.GetValue(files,static key=>FileLabels.Disambiguate(((Change[])key).Select(f=>f.Path)));
    static Dictionary<string,string> HistoryLabels(FileDelta[] files)=>
        FileNames.GetValue(files,static key=>FileLabels.Disambiguate(((FileDelta[])key).Select(f=>f.Path)));

    readonly Dictionary<(string Value,int Size,int Weight),int> labelWidths=[];
    string? labelFont;
    int LabelWidth(string value,int size,int weight)
    {
        if(labelFont!=prefs.Fonts.UiFamily||labelWidths.Count>=4096)
        {
            labelWidths.Clear();
            labelFont=prefs.Fonts.UiFamily;
        }
        var key=(value,size,weight);
        if(labelWidths.TryGetValue(key,out int width))return width;
        return labelWidths[key]=TextWidth(value,size,weight);
    }

    // Keep the extension or the last path component visible. Cut only at text element boundaries.
    string FitLabel(string value,int width,int size,int weight=400,bool path=false)
    {
        if(value.Length==0||LabelWidth(value,size,weight)<=width)return value;
        int slash=path?value.LastIndexOfAny(['/','\\']):-1;
        if(slash>=0)
        {
            string tail="…"+value[slash..];
            if(LabelWidth(tail,size,weight)<=width)
            {
                int root=value.IndexOfAny(['/','\\']);
                for(int at=slash;at>root;)
                {
                    at=value.LastIndexOfAny(['/','\\'],at-1);
                    if(at<=root||LabelWidth("…"+value[at..],size,weight)>width)break;
                    tail="…"+value[at..];
                }
                string both=value[..(root+1)]+tail;
                return root!=slash&&LabelWidth(both,size,weight)<=width?both:tail;
            }
            value=value[(slash+1)..];
        }
        if(value.Length==0)return "…";
        var starts=StringInfo.ParseCombiningCharacters(value);
        int lo=0,hi=starts.Length;
        string Fit(int length)
        {
            int end=path?(length+1)/2:Math.Min(8,(length+1)/2);
            return value[..starts[length-end]]+"…"+(end==0?"":value[starts[^end]..]);
        }
        while(hi-lo>1)
        {
            int mid=(lo+hi)/2;
            if(LabelWidth(Fit(mid),size,weight)<=width)lo=mid;else hi=mid;
        }
        return Fit(lo);
    }

    Node FileLabel(string path,Dictionary<string,string> labels,int width)
    {
        var label=labels.TryGetValue(path,out var unique)?unique:Path.GetFileName(path);
        int size=prefs.Fonts.UiSize-1;
        if(label.Length*size>width)label=FitLabel(label,width,size);
        return Hint(path,T(label,"small grow"));
    }
}
