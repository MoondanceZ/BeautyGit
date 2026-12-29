using System.Text.RegularExpressions;

namespace BeautyGit.Core;

public sealed record DiffLine(char Kind,string Text,int? Before,int? After)
{
    public int ChangeIndex {get;init;}=-1;
    public int Number {get;init;}=-1;
}
public readonly record struct LinePair(DiffLine? Left,DiffLine? Right);
public readonly record struct DiffChange(int Hunk,int LineIndex,int Before,int After,int Deleted,int Added);

public sealed record DiffHunk(string Label,string Raw,DiffLine[] Lines)
{
    // Pair contiguous deletion/insertion runs without shifting subsequent context lines.
    public IEnumerable<LinePair> SideBySide()
    {
        int i=0;
        while(i<Lines.Length)
        {
            var line=Lines[i];
            if(line.Kind is not ('+' or '-')){yield return new(line,line);i++;continue;}
            int left=i;
            while(i<Lines.Length&&Lines[i].Kind=='-')i++;
            int deletions=i-left;
            // Git may insert a missing-newline marker between the old and new lines.
            DiffLine? oldNote=deletions>0&&i<Lines.Length&&Lines[i].Kind=='\\'?Lines[i++]:null;
            int right=i;
            while(i<Lines.Length&&Lines[i].Kind=='+')i++;
            int additions=i-right;
            DiffLine? newNote=additions>0&&i<Lines.Length&&Lines[i].Kind=='\\'?Lines[i++]:null;
            for(int j=0;j<Math.Max(deletions,additions);j++)
                yield return new(j<deletions?Lines[left+j]:null,j<additions?Lines[right+j]:null);
            if(oldNote!=null||newNote!=null)yield return new(oldNote,newNote);
        }
    }
}

public sealed partial record PatchView(string Header,DiffHunk[] Hunks,int Added,int Deleted)
{
    public DiffChange[] Changes {get;private init;}=[];
    static readonly Regex Start=new(@"^@@ -(\d+)(?:,\d+)? \+(\d+)(?:,(\d+))? @@",RegexOptions.CultureInvariant);
    public static PatchView Parse(string patch,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        // Keep offsets into the original text so staging gets the exact bytes
        // for each hunk, including CRLFs and a missing final newline.
        string label="";
        var hunks=new List<DiffHunk>();
        var content=new List<DiffLine>();
        var changes=new List<DiffChange>();
        int old=0,next=0,added=0,deleted=0,at=-1,first=-1;
        // Context separates changes even within one hunk. A missing-newline note
        // between removed and added lines is still part of the same replacement.
        int start=-1,before=0,after=0;
        void FinishChange()
        {
            if(start<0)return;
            changes.Add(new(hunks.Count,start,before,after,old-before,next-after));
            start=-1;
        }
        void Finish(int end)
        {
            if(at<0)return;
            FinishChange();
            hunks.Add(new(label,patch[at..end],content.ToArray()));
            content.Clear();
        }
        int i=0;
        foreach(var range in patch.AsSpan().Split('\n'))
        {
            if((i++&1023)==0)ct.ThrowIfCancellationRequested();
            var row=patch.AsSpan()[range];
            if(row.StartsWith("@@ ",StringComparison.Ordinal)&&Start.Match(row.ToString()) is {Success:true} header)
            {
                int offset=range.Start.Value;
                Finish(offset);at=offset;if(first<0)first=at;
                label=row.TrimEnd('\r').ToString();
                old=int.Parse(header.Groups[1].ValueSpan);next=int.Parse(header.Groups[2].ValueSpan);
                // With zero context, +N,0 means the gap immediately after line N.
                if(header.Groups[3].Value=="0")next++;
                continue;
            }
            if(at<0||row.Length==0)continue;
            if(row[0]=='\\'){content.Add(new('\\',row.ToString(),null,null));continue;}
            string text=row[1..].TrimEnd('\r').ToString();
            if(start<0&&row[0] is '-' or '+'){start=content.Count;before=old;after=next;}
            switch(row[0])
            {
                case ' ':FinishChange();content.Add(new(' ',text,old++,next++));break;
                case '-':content.Add(new('-',text,old++,null){ChangeIndex=changes.Count,Number=deleted+added});deleted++;break;
                case '+':content.Add(new('+',text,null,next++){ChangeIndex=changes.Count,Number=deleted+added});added++;break;
            }
        }
        Finish(patch.Length);
        return new(first<0?patch:patch[..first],hunks.ToArray(),added,deleted){Changes=changes.ToArray()};
    }
    public bool SupportsPartial=>Hunks.Length>0&&Header.StartsWith("diff --git ",StringComparison.Ordinal)
        &&Header.Contains("\n--- a/")&&Header.Contains("\n+++ b/")&&!Header.Contains("\nold mode ")
        &&!Header.Contains("\nrename ")&&!Header.Contains("\ncopy ")&&!Header.Contains(" 160000")
        &&!Header.Contains('\ufffd')&&!Hunks.Any(h=>h.Raw.Contains('\ufffd')||h.Raw.Contains("\ndiff --git "));
}
