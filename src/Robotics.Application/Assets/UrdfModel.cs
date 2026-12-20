using System.Globalization;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using Robotics.Application.Identity;
using Robotics.Domain.Records;

namespace Robotics.Application.Assets;
public sealed record AttachUrdf(Guid Version,string Base64);
public sealed record UrdfJoint(string Name,string Type,string Parent,string Child,double[] OriginXyz,double[] OriginRpy,double[]? Axis,double? Lower,double? Upper,double? Effort,double? Velocity);
public sealed record UrdfStructure(string Sha256,string RobotName,string RootLink,string[] Links,UrdfJoint[] Joints);
public interface IRobotModels
{
    Task<UrdfStructure?> FindAsync(RecordScope scope,Guid id,CancellationToken ct);
    Task<SavedIdentity> AttachAsync(SessionPrincipal actor,Guid id,AttachUrdf request,CancellationToken ct);
}
public static class UrdfParser
{
    public const int MaximumBytes=16384;
    public static UrdfStructure Parse(string base64)
    {
        if(string.IsNullOrWhiteSpace(base64)||base64.Length>21848)throw new ArgumentException("URDF must be a base64-encoded file of at most 16 KiB.");
        byte[] bytes;
        try{bytes=Convert.FromBase64String(base64);}catch(FormatException){throw new ArgumentException("Invalid URDF file encoding.");}
        if(bytes.Length is <1 or >MaximumBytes)throw new ArgumentException("URDF size exceeds limit.");
        XDocument document;
        try{
            using var stream=new MemoryStream(bytes,false);
            using var reader=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=32768,MaxCharactersFromEntities=0});
            document=XDocument.Load(reader);
        }catch(XmlException){throw new ArgumentException("Malformed or unsupported URDF XML.");}
        if(document.Root is not {} root||root.Name!="robot")throw new ArgumentException("A URDF robot root is required; expanded URDF only.");
        var name=Name(root,"name");var links=root.Elements("link").Select(x=>Name(x,"name")).ToArray();
        if(links.Length is <1 or >128||links.Distinct(StringComparer.Ordinal).Count()!=links.Length)throw new ArgumentException("URDF requires 1–128 unique links.");
        var linkSet=links.ToHashSet(StringComparer.Ordinal);
        var elements=root.Elements("joint").ToArray();if(elements.Length!=links.Length-1)throw new ArgumentException("URDF must form a single connected tree.");
        var joints=new List<UrdfJoint>();var children=new HashSet<string>(StringComparer.Ordinal);var names=new HashSet<string>(StringComparer.Ordinal);
        foreach(var element in elements)
        {
            var joint=Name(element,"name");var type=Name(element,"type");
            if(!names.Add(joint)||type is not ("fixed" or "revolute" or "continuous" or "prismatic"))throw new ArgumentException("Joint names must be unique; supported types are fixed, revolute, continuous and prismatic.");
            if(element.Elements("mimic").Any())throw new ArgumentException("Mimic joints are not supported by this structural import profile.");
            var parent=Name(ExactlyOne(element,"parent"),"link");var child=Name(ExactlyOne(element,"child"),"link");
            if(parent==child||!linkSet.Contains(parent)||!linkSet.Contains(child)||!children.Add(child))throw new ArgumentException("Invalid joint parent/child tree.");
            var origin=Optional(element,"origin");var xyz=Vector(origin,"xyz",[0,0,0]);var rpy=Vector(origin,"rpy",[0,0,0]);
            var axis=type=="fixed"?null:Vector(Optional(element,"axis"),"xyz",[1,0,0]);
            if(axis is not null&&axis.All(x=>x==0))throw new ArgumentException("A moving joint must have a nonzero axis.");
            var limit=Optional(element,"limit");
            double? lower=null,upper=null,effort=null,velocity=null;
            if(type is "revolute" or "prismatic"){
                if(limit is null)throw new ArgumentException("Bounded joint requires limits.");
                lower=Number(limit,"lower");upper=Number(limit,"upper");
                if(lower>upper)throw new ArgumentException("Joint lower limit exceeds upper limit.");
            }
            if(type!="fixed"){
                if(limit is null)throw new ArgumentException("Moving joint requires effort and velocity limits.");
                effort=Number(limit,"effort");velocity=Number(limit,"velocity");
                if(effort<0||velocity<0)throw new ArgumentException("Joint effort and velocity must be nonnegative.");
            }
            joints.Add(new(joint,type,parent,child,xyz,rpy,axis,lower,upper,effort,velocity));
        }
        var roots=links.Where(x=>!children.Contains(x)).ToArray();if(roots.Length!=1)throw new ArgumentException("URDF must have one root link.");
        var reached=new HashSet<string>(StringComparer.Ordinal);var pending=new Stack<string>();pending.Push(roots[0]);
        while(pending.TryPop(out var link)){
            if(!reached.Add(link))throw new ArgumentException("URDF tree contains a cycle.");
            foreach(var j in joints.Where(j=>j.Parent==link))pending.Push(j.Child);
        }
        if(reached.Count!=links.Length)throw new ArgumentException("URDF contains disconnected or cyclic links.");
        return new(Convert.ToHexStringLower(SHA256.HashData(bytes)),name,roots[0],links,joints.ToArray());
    }
    private static string Name(XElement e,string field)=>IdentityRules.Name((string?)e.Attribute(field)??"",120);
    private static XElement ExactlyOne(XElement e,string name)=>Optional(e,name)??throw new ArgumentException("Required URDF element missing.");
    private static XElement? Optional(XElement e,string name){
        var children=e.Elements(name).Take(2).ToArray();
        if(children.Length>1)throw new ArgumentException("Repeated URDF element.");
        return children.FirstOrDefault();
    }
    private static double Finite(string? v){
        if(!double.TryParse(v,NumberStyles.Float,CultureInfo.InvariantCulture,out var result)||!double.IsFinite(result))throw new ArgumentException("URDF numeric fields must be finite.");
        return result;
    }
    private static double Number(XElement e,string name)=>Finite((string?)e.Attribute(name));
    private static double[] Vector(XElement? e,string field,double[] fallback){
        if(e?.Attribute(field) is not {} attribute)return fallback;
        var parts=attribute.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        if(parts.Length!=3)throw new ArgumentException("URDF vectors require three coordinates.");
        return parts.Select(Finite).ToArray();
    }
}
