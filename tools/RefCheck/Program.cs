using System; using System.Collections.Immutable; using System.IO; using System.Linq; using System.Reflection; using System.Reflection.Metadata; using System.Reflection.PortableExecutable;
// Checks that every member a plugin DLL references in YARG's and Unity's assemblies exists in another YARG install,
// with the same signature. Usage: RefCheck <plugin.dll> <YARG_Data/Managed> [assembly names to check...]
if (args.Length < 2) { Console.Error.WriteLine("Usage: RefCheck <plugin.dll> <YARG_Data/Managed> [assembly names...]"); return 2; }
var plugin = args[0]; var dir = args[1];
var only = (args.Length > 2 ? args.Skip(2) : new[] { "Assembly-CSharp", "Assembly-CSharp-firstpass", "YARG.Core", "YARG.Core.Package",
    "UnityEngine.CoreModule", "UnityEngine.UI", "UnityEngine.UIModule", "Unity.TextMeshPro", "Unity.InputSystem", "UniTask" }).ToHashSet();
var dlls = Directory.GetFiles(dir, "*.dll");
using var ctx = new MetadataLoadContext(new PathAssemblyResolver(dlls), "mscorlib");
using var pe = new PEReader(File.OpenRead(plugin)); var md = pe.GetMetadataReader();
var prov = new Prov(md); int bad = 0, ok = 0;
string TypeName(EntityHandle h) => prov.Name(h);
string Scope(EntityHandle h) { if (h.Kind != HandleKind.TypeReference) return null; var tr = md.GetTypeReference((TypeReferenceHandle)h);
  if (tr.ResolutionScope.Kind == HandleKind.TypeReference) return Scope(tr.ResolutionScope);
  return tr.ResolutionScope.Kind == HandleKind.AssemblyReference ? md.GetString(md.GetAssemblyReference((AssemblyReferenceHandle)tr.ResolutionScope).Name) : null; }
foreach (var h in md.MemberReferences) {
  var mr = md.GetMemberReference(h); var parent = mr.Parent; string asmName;
  string tname;
  if (parent.Kind == HandleKind.TypeSpecification) { var ts = md.GetTypeSpecification((TypeSpecificationHandle)parent); tname = ts.DecodeSignature(prov, null); asmName = null; continue; }
  else if (parent.Kind == HandleKind.TypeReference) { tname = TypeName(parent); asmName = Scope(parent); } else continue;
  if (!only.Contains(asmName)) continue;
  string name = md.GetString(mr.Name);
  Type t = null; try { t = ctx.LoadFromAssemblyName(asmName).GetType(tname); } catch {}
  if (t == null) { bad++; Console.WriteLine($"MISSING TYPE {tname} [{asmName}]"); continue; }
  string sig;
  if (mr.GetKind() == MemberReferenceKind.Method) { var s = mr.DecodeMethodSignature(prov, null); sig = s.ReturnType + " (" + string.Join(",", s.ParameterTypes) + ")";
    var all = BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
    var cands = name == ".ctor" ? t.GetConstructors(all).Cast<MethodBase>() : t.GetMethods(all).Where(m => m.Name == name).Cast<MethodBase>();
    bool found = cands.Any(m => Sig(m) == sig);
    if (found) ok++; else { bad++; Console.WriteLine($"MISSING {tname}::{name} {sig}\n   have: {string.Join(" | ", cands.Select(Sig))}"); } }
  else { var ft = mr.DecodeFieldSignature(prov, null); var f = t.GetField(name, BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static);
    if (f != null && Norm(f.FieldType) == ft) ok++; else { bad++; Console.WriteLine($"MISSING FIELD {tname}::{name} {ft}"); } }
}
Console.WriteLine($"{ok} references resolved, {bad} missing"); return bad == 0 ? 0 : 1;
static string Sig(MethodBase m) { var g = m.IsGenericMethod ? ((MethodInfo)m).GetGenericMethodDefinition() : m;
  string ret = g is MethodInfo mi ? Norm(mi.ReturnType) : "System.Void"; return ret + " (" + string.Join(",", g.GetParameters().Select(p => Norm(p.ParameterType))) + ")"; }
static string Norm(Type t) { if (t.IsGenericParameter) return (t.DeclaringMethod != null ? "!!" : "!") + t.GenericParameterPosition;
  if (t.IsByRef) return Norm(t.GetElementType()) + "&"; if (t.IsArray) return Norm(t.GetElementType()) + "[]"; if (t.IsPointer) return Norm(t.GetElementType()) + "*";
  if (t.IsGenericType) { var d = t.GetGenericTypeDefinition(); return Clean(d) + "<" + string.Join(",", t.GetGenericArguments().Select(Norm)) + ">"; }
  return Clean(t); }
static string Clean(Type t) => (t.FullName ?? t.Name).Replace('+', '/');
class Prov : ISignatureTypeProvider<string, object> {
  readonly MetadataReader md; public Prov(MetadataReader m) => md = m;
  public string Name(EntityHandle h) { if (h.Kind == HandleKind.TypeReference) { var tr = md.GetTypeReference((TypeReferenceHandle)h);
      var n = md.GetString(tr.Name); var ns = md.GetString(tr.Namespace);
      if (tr.ResolutionScope.Kind == HandleKind.TypeReference) return Name(tr.ResolutionScope) + "+" + n; return ns.Length > 0 ? ns + "." + n : n; }
    var td = md.GetTypeDefinition((TypeDefinitionHandle)h); var dn = md.GetString(td.Name); var dns = md.GetString(td.Namespace); return dns.Length > 0 ? dns + "." + dn : dn; }
  public string GetArrayType(string e, ArrayShape s) => e + "[]"; public string GetByReferenceType(string e) => e + "&";
  public string GetFunctionPointerType(MethodSignature<string> s) => "fnptr";
  public string GetGenericInstantiation(string g, ImmutableArray<string> a) => g + "<" + string.Join(",", a) + ">";
  public string GetGenericMethodParameter(object c, int i) => "!!" + i; public string GetGenericTypeParameter(object c, int i) => "!" + i;
  public string GetModifiedType(string m, string u, bool r) => u; public string GetPinnedType(string e) => e; public string GetPointerType(string e) => e + "*";
  public string GetPrimitiveType(PrimitiveTypeCode c) => c switch { PrimitiveTypeCode.Void=>"System.Void",PrimitiveTypeCode.Boolean=>"System.Boolean",PrimitiveTypeCode.Char=>"System.Char",PrimitiveTypeCode.SByte=>"System.SByte",PrimitiveTypeCode.Byte=>"System.Byte",PrimitiveTypeCode.Int16=>"System.Int16",PrimitiveTypeCode.UInt16=>"System.UInt16",PrimitiveTypeCode.Int32=>"System.Int32",PrimitiveTypeCode.UInt32=>"System.UInt32",PrimitiveTypeCode.Int64=>"System.Int64",PrimitiveTypeCode.UInt64=>"System.UInt64",PrimitiveTypeCode.Single=>"System.Single",PrimitiveTypeCode.Double=>"System.Double",PrimitiveTypeCode.String=>"System.String",PrimitiveTypeCode.Object=>"System.Object",PrimitiveTypeCode.IntPtr=>"System.IntPtr",PrimitiveTypeCode.UIntPtr=>"System.UIntPtr",PrimitiveTypeCode.TypedReference=>"System.TypedReference",_=>c.ToString() };
  public string GetSZArrayType(string e) => e + "[]";
  public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k) => Name(h).Replace('+','/');
  public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k) => Name(h).Replace('+','/');
  public string GetTypeFromSpecification(MetadataReader r, object c, TypeSpecificationHandle h, byte k) => r.GetTypeSpecification(h).DecodeSignature(this, c);
}
