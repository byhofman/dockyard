using System.Reflection;
using System.Reflection.Emit;
using Dockyard.Setup;

namespace Dockyard.Setup.Tests;

public sealed class LayeringTests
{
    static readonly string[] Layers = ["Dockyard.Core", "Dockyard.Hosts", "Dockyard.Setup"];

    static readonly Dictionary<short, OpCode> OpCodes = typeof(System.Reflection.Emit.OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(o => o.Value);

    static int Layer(Type type)
    {
        while (type.DeclaringType is { } outer) type = outer;
        var ns = type.Namespace ?? "";
        for (var i = Layers.Length - 1; i >= 0; i--)
            if (ns == Layers[i] || ns.StartsWith(Layers[i] + ".", StringComparison.Ordinal)) return i;
        return -1;
    }

    [Fact]
    public void Core_and_Hosts_never_reach_back_into_a_higher_layer()
    {
        var assembly = typeof(DockyardSetup).Assembly;
        var backReferences = assembly.GetTypes()
            .Where(t => Layer(t) >= 0 || t.Namespace?.StartsWith("Dockyard.Shared", StringComparison.Ordinal) == true)
            .SelectMany(t => Uses(t).Where(used => used.Assembly == assembly && Layer(used) > Layer(t)).Select(used => $"{Name(t)} -> {Name(used)}"))
            .Distinct()
            .Order()
            .ToArray();

        Assert.True(backReferences.Length == 0, string.Join(Environment.NewLine, backReferences));
    }

    [Fact]
    public void A_file_declares_the_namespace_of_its_folder()
    {
        var src = Path.Combine(Root(), "src", "Dockyard.Setup");
        var wrong = new[] { ("Core", "Dockyard.Core"), ("Hosts", "Dockyard.Hosts") }
            .SelectMany(pair => Directory.EnumerateFiles(Path.Combine(src, pair.Item1), "*.cs", SearchOption.AllDirectories)
                .Where(file => !File.ReadLines(file).Any(line => line.Trim() == $"namespace {pair.Item2};"))
                .Select(file => Path.GetRelativePath(src, file)))
            .Concat(Directory.EnumerateFiles(src, "*.cs", SearchOption.TopDirectoryOnly)
                .Where(file => !File.ReadLines(file).Any(line => line.Trim() == "namespace Dockyard.Setup;"))
                .Select(Path.GetFileName))
            .ToArray();

        Assert.Empty(wrong);
    }

    [Fact]
    public void The_scan_sees_a_reference_made_only_inside_a_method_body()
    {
        Assert.Contains(typeof(Layered), Uses(typeof(LayeringProbe)));
    }

    sealed class Layered;

    static class LayeringProbe
    {
        public static object Make() => new Layered();
    }

    static string Name(Type type) => type.FullName ?? type.Name;

    static string Root()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Dockyard.slnx"))) root = Path.GetDirectoryName(root)!;
        return root;
    }

    static IEnumerable<Type> Uses(Type type)
    {
        var found = new HashSet<Type>();
        void Add(Type? t)
        {
            if (t is null) return;
            if (t.HasElementType) { Add(t.GetElementType()); return; }
            if (t.IsGenericParameter || !found.Add(t)) return;
            if (t.IsConstructedGenericType) foreach (var arg in t.GetGenericArguments()) Add(arg);
        }

        Add(type.BaseType);
        foreach (var i in type.GetInterfaces()) Add(i);
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var f in type.GetFields(all)) Add(f.FieldType);
        foreach (var p in type.GetProperties(all)) Add(p.PropertyType);
        foreach (var e in type.GetEvents(all)) Add(e.EventHandlerType);
        foreach (var method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
        {
            if (method is MethodInfo info) Add(info.ReturnType);
            foreach (var p in method.GetParameters()) Add(p.ParameterType);
            var body = method.GetMethodBody();
            if (body is null) continue;
            foreach (var local in body.LocalVariables) Add(local.LocalType);
            foreach (var clause in body.ExceptionHandlingClauses)
                if (clause.Flags == ExceptionHandlingClauseOptions.Clause) Add(clause.CatchType);
            foreach (var member in Members(method, body.GetILAsByteArray()!))
                switch (member)
                {
                    case Type t: Add(t); break;
                    case MethodBase m: Add(m.DeclaringType); if (m is MethodInfo mi) { Add(mi.ReturnType); if (mi.IsGenericMethod) foreach (var a in mi.GetGenericArguments()) Add(a); } break;
                    case FieldInfo f: Add(f.DeclaringType); Add(f.FieldType); break;
                }
        }
        foreach (var nested in type.GetNestedTypes(all)) foreach (var t in Uses(nested)) found.Add(t);
        return found;
    }

    static IEnumerable<MemberInfo> Members(MethodBase method, byte[] il)
    {
        var typeArgs = method.DeclaringType is { IsGenericType: true } d ? d.GetGenericArguments() : null;
        var methodArgs = method.IsGenericMethod ? method.GetGenericArguments() : null;
        var at = 0;
        while (at < il.Length)
        {
            short value = il[at++];
            if (value == 0xFE) value = (short)(0xFE00 | il[at++]);
            var op = OpCodes[value];
            switch (op.OperandType)
            {
                case OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineType or OperandType.InlineTok:
                    MemberInfo? member;
                    try { member = method.Module.ResolveMember(BitConverter.ToInt32(il, at), typeArgs, methodArgs); }
                    catch (ArgumentException) { member = null; }
                    if (member is not null) yield return member;
                    at += 4;
                    break;
                case OperandType.InlineSwitch:
                    at += 4 + 4 * BitConverter.ToInt32(il, at);
                    break;
                case OperandType.InlineI8 or OperandType.InlineR:
                    at += 8;
                    break;
                case OperandType.InlineNone:
                    break;
                case OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar:
                    at += 1;
                    break;
                case OperandType.InlineVar:
                    at += 2;
                    break;
                default:
                    at += 4;
                    break;
            }
        }
    }
}
