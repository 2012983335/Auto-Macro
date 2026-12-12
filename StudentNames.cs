using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BAAxis;

internal sealed record StudentName(int Id,string Name,string[] Aliases);
internal static class StudentNames
{
    public static readonly StudentName[] Students=Load();
    private static readonly Dictionary<string,StudentName[]> Index=Students
        .SelectMany(student=>student.Aliases.Select(alias=>(Alias:Normalize(alias),Student:student)))
        .Where(item=>item.Alias.Length>0).GroupBy(item=>item.Alias)
        .ToDictionary(group=>group.Key,group=>group.Select(item=>item.Student).DistinctBy(student=>student.Id).ToArray());
    private static readonly Dictionary<char,string[]> Keys=Index.Keys.GroupBy(name=>name[0]).ToDictionary(group=>group.Key,
        group=>group.OrderByDescending(name=>name.Length).ThenBy(name=>name,StringComparer.Ordinal).ToArray());
    public static string Normalize(string text) => Regex.Replace(text.Normalize(NormalizationForm.FormKC),@"\s+","").ToUpperInvariant();
    private static StudentName[] Load()
    {
        using var stream=typeof(StudentNames).Assembly.GetManifestResourceStream("BAAxis.StudentNames")!;
        return JsonSerializer.Deserialize<StudentName[]>(stream)!;
    }
    public static (StudentName Student,int Length)? Match(string text)
    {
        if(text.Length==0 || !Keys.TryGetValue(text[0],out var candidates)) return null;
        string? name=candidates.FirstOrDefault(key=>text.StartsWith(key,StringComparison.Ordinal));
        if(name==null) return null;
        var matches=Index[name];
        if(matches.Length>1) throw new ArgumentException($"别名「{name}」有歧义，请使用完整名字：{string.Join("、",matches.Select(student=>student.Name))}。");
        return (matches[0],name.Length);
    }
    internal static Dictionary<string,StudentName> ResolveAliases(IEnumerable<StudentAlias>? aliases)
    {
        var targets=new Dictionary<string,string>();
        int row = 0;
        foreach(var alias in aliases??[])
        {
            row++;
            string from=Normalize(alias.From??""),to=Normalize(alias.To??"");
            if(from.Length==0 || to.Length==0) throw new ArgumentException($"名字映射第 {row} 行的 A 和 B 都需要填写。");
            if (targets.TryGetValue(from, out var previous) && previous != to)
                throw new ArgumentException($"名字映射第 {row} 行的「{alias.From}」与前面的目标「{previous}」冲突。");
            targets[from]=to;
        }
        var resolved=new Dictionary<string,StudentName>();
        foreach(string from in targets.Keys)
        {
            string target=targets[from];
            var visited=new HashSet<string> {from};
            while(targets.TryGetValue(target,out string? next) && next!=target)
            {
                if(!visited.Add(target)) throw new ArgumentException($"名字映射「{from}」存在循环。");
                target=next;
            }
            var match=Match(target);
            if(!match.HasValue || match.Value.Length!=target.Length)
                throw new ArgumentException($"名字映射「{from}」的目标「{target}」无法识别，请为 B 填写学生全名或已有别名。");
            resolved[from]=match.Value.Student;
        }
        return resolved;
    }
    private static (StudentName Student,int Length)? MatchCustom(string text,Dictionary<string,StudentName> aliases)
    {
        if (aliases.Count == 0) return Match(text);
        string? custom=null;
        foreach(var alias in aliases.Keys)
            if(alias.Length > (custom?.Length ?? 0) && text.StartsWith(alias,StringComparison.Ordinal)) custom=alias;
        // A user mapping overrides the same built-in name. Longer names still win.
        int builtInLength=0;
        if(text.Length>0 && Keys.TryGetValue(text[0],out var keys))
            builtInLength=keys.FirstOrDefault(key=>text.StartsWith(key,StringComparison.Ordinal))?.Length??0;
        if(custom!=null && custom.Length>=builtInLength) return (aliases[custom],custom.Length);
        return Match(text);
    }
    private static (string Text,int[] Starts,int[] Ends) SourceMap(string line)
    {
        var text=new StringBuilder();var starts=new List<int>();var ends=new List<int>();
        var elements=System.Globalization.StringInfo.GetTextElementEnumerator(line);
        while(elements.MoveNext())
        {
            string element=elements.GetTextElement();
            foreach(char character in element.Normalize(NormalizationForm.FormKC).ToUpperInvariant())
            {
                if(char.IsWhiteSpace(character)) continue;
                text.Append(character);starts.Add(elements.ElementIndex);ends.Add(elements.ElementIndex+element.Length);
            }
        }
        return (text.ToString(),starts.ToArray(),ends.ToArray());
    }
    public static AutoGuideSession.Step[] Parse(string text,IEnumerable<StudentAlias>? aliases=null, ISet<int>? transitions=null)
    {
        var custom=ResolveAliases(aliases);
        var result=new List<AutoGuideSession.Step>();
        int lineNumber=0;
        foreach(string line in text.Replace("\r\n","\n").Replace('\r','\n').Split('\n'))
        {
            lineNumber++;
            if(string.IsNullOrWhiteSpace(line) || line.Trim()==GuideOverlay.PageSeparator) continue;
            if (line.Trim() == GuideOverlay.TransitionSeparator)
            {
                transitions?.Add(result.Count);
                continue;
            }
            var source=SourceMap(line);
            string remaining=source.Text;
            try
            {
                while(remaining.Length>0)
                {
                    remaining=remaining.TrimStart('、',',','，','→',';','；');
                    if(remaining.Length==0) break;
                    int start=source.Text.Length-remaining.Length;
                    ReadRemarks(ref remaining);
                    if(remaining.Length==0)
                    {
                        if(result.Count>0) result[^1]=result[^1] with {Text=result[^1].Text+" "+line.Trim()};
                        break;
                    }
                    var cost=Regex.Match(remaining,@"^\d+(?:\.\d+)?C");
                    if(cost.Success){remaining=remaining[cost.Length..];}
                    else if(remaining.StartsWith("最速")){remaining=remaining[2..];}
                    ReadRemarks(ref remaining);
                    var match=MatchCustom(remaining,custom);
                    bool copied=false;
                    if(!match.HasValue && remaining.StartsWith('C'))
                    {
                        var copiedStudent=MatchCustom(remaining[1..],custom);
                        if(copiedStudent.HasValue)
                        {
                            copied=true;match=copiedStudent;remaining=remaining[1..];
                        }
                    }
                    int id;
                    if(match.HasValue){id=match.Value.Student.Id;remaining=remaining[match.Value.Length..];}
                    else if(remaining.Length>0 && remaining[0] is >= 'A' and <= 'D')
                    {id=0;remaining=remaining[1..];}
                    else throw new ArgumentException($"无法识别「{remaining}」，请按 nc 学生名填写，或使用完整名字。");
                    int count=0;
                    if(remaining.StartsWith('*'))
                    {
                        var repeat=Regex.Match(remaining,@"^\*(\d+)");
                        if(!repeat.Success || !int.TryParse(repeat.Groups[1].Value,out count) || count is <1 or >99)
                            throw new ArgumentException("操作次数须为 1–99。");
                        remaining=remaining[repeat.Length..];
                    }
                    if(id==20041 && remaining.StartsWith("复制"))
                    {
                        remaining=remaining[2..];
                        var target=MatchCustom(remaining,custom);
                        if(target.HasValue){remaining=remaining[target.Value.Length..];}
                        else if(remaining.Length>0 && remaining[0] is >= 'A' and <= 'D'){remaining=remaining[1..];}
                    }
                    if(id==10086 && count>3) throw new ArgumentException("礼奈每轮最多三枪。");
                    ReadRemarks(ref remaining);
                    int end=source.Text.Length-remaining.Length;
                    string display=line[source.Starts[start]..source.Ends[end-1]].Trim();
                    result.Add(new(display,id==10086,id==10134 && count>0,count,id,copied,lineNumber));
                }
            }
            catch(ArgumentException ex){throw new GuideLineException(lineNumber, ex.Message);}
        }
        return result.ToArray();
    }
    private static void ReadRemarks(ref string remaining)
    {
        while(remaining.StartsWith('('))
        {
            int depth=0,end=0;
            for(;end<remaining.Length;end++)
            {
                if(remaining[end]=='(') depth++;
                else if(remaining[end]==')' && --depth==0) break;
            }
            if(depth!=0) throw new ArgumentException("备注括号未闭合。");
            remaining=remaining[(end+1)..];
        }
    }
}
