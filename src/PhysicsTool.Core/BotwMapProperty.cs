using BymlLibrary;
using System.Globalization;

namespace PhysicsTool.Core;

internal sealed record BotwMapProperty(string Path, BymlNodeType Type, string Value, bool Editable)
{
    internal static IReadOnlyList<BotwMapProperty> Read(IDictionary<string,Byml> map)
    {
        var fields=new List<BotwMapProperty>();
        foreach(var (key,node) in map.OrderBy(p=>p.Key,StringComparer.Ordinal))
            if(key is not ("Translate" or "Rotate" or "Scale" or "HashId" or "UnitConfigName")) Walk(node,Escape(key),key!="LinksToObj");
        return fields;
        void Walk(Byml node,string path,bool editable)
        {
            if(node.Type==BymlNodeType.Map){foreach(var (key,child) in node.GetMap().OrderBy(p=>p.Key,StringComparer.Ordinal))Walk(child,path+"/"+Escape(key),editable);return;}
            if(node.Type==BymlNodeType.Array){var a=node.GetArray();for(int i=0;i<a.Count;i++)Walk(a[i],path+"/"+i,editable);return;}
            string? value=node.Type switch {
                BymlNodeType.String=>node.GetString(), BymlNodeType.Bool=>node.GetBool()?"true":"false",
                BymlNodeType.Int=>node.GetInt().ToString(CultureInfo.InvariantCulture),
                BymlNodeType.UInt32=>node.GetUInt32().ToString(CultureInfo.InvariantCulture),
                BymlNodeType.Int64=>node.GetInt64().ToString(CultureInfo.InvariantCulture),
                BymlNodeType.UInt64=>node.GetUInt64().ToString(CultureInfo.InvariantCulture),
                BymlNodeType.Float=>node.GetFloat().ToString("R",CultureInfo.InvariantCulture),
                BymlNodeType.Double=>node.GetDouble().ToString("R",CultureInfo.InvariantCulture), _=>null };
            fields.Add(new(path,node.Type,value??"["+node.Type+"]",editable&&value!=null));
        }
    }
    private static string Escape(string s)=>s.Replace("~","~0").Replace("/","~1");
    private static string Unescape(string s)=>s.Replace("~1","/").Replace("~0","~");
    internal Byml Parse(string value)
    {
        var c=CultureInfo.InvariantCulture;
        return Type switch {
            BymlNodeType.String=>new(value), BymlNodeType.Bool=>new(bool.Parse(value)),
            BymlNodeType.Int=>new(int.Parse(value,c)), BymlNodeType.UInt32=>new(uint.Parse(value,c)),
            BymlNodeType.Int64=>new(long.Parse(value,c)), BymlNodeType.UInt64=>new(ulong.Parse(value,c)),
            BymlNodeType.Float=>new(Finite(float.Parse(value,c))), BymlNodeType.Double=>new(Finite(double.Parse(value,c))),
            _=>throw new ArgumentException("Unsupported property type.") };
    }
    private static float Finite(float v)=>float.IsFinite(v)?v:throw new ArgumentException("Property must be finite.");
    private static double Finite(double v)=>double.IsFinite(v)?v:throw new ArgumentException("Property must be finite.");
    internal void Write(IDictionary<string,Byml> map)
    {
        var parts=Path.Split('/').Select(Unescape).ToArray();
        if(parts.Length==1){map[parts[0]]=Parse(Value);return;}
        var node=map[parts[0]];
        foreach(string part in parts[1..^1])node=node.Type==BymlNodeType.Array?node.GetArray()[int.Parse(part,CultureInfo.InvariantCulture)]:node.GetMap()[part];
        if(node.Type==BymlNodeType.Array)node.GetArray()[int.Parse(parts[^1],CultureInfo.InvariantCulture)]=Parse(Value);
        else node.GetMap()[parts[^1]]=Parse(Value);
    }
}
