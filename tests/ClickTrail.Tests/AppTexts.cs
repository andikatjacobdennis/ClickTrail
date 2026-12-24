using System.Collections;
using System.Collections.Immutable;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Resources;
using System.Text;
using System.Windows.Baml2006;
using System.Xaml;
using ClickTrail.Presentation.Controls;

namespace ClickTrail.Tests;

/// <summary>
/// Every text that the program gives to be translated, read from its built files: the calls of T and N in the code, and {ctl:T '...'} in the
/// windows. So the list for translators cannot forget one.
/// </summary>
internal static class AppTexts
{
    /// <summary>A text and where it is met: the class, or the file of a window.</summary>
    public sealed record Found(string Owner, string Text);

    private static readonly Lazy<(IReadOnlyList<Found> Texts, IReadOnlyList<string> Unknown)> _all = new(Gather);

    /// <summary>Every text, those of the windows first. One that is met in several places is there several times.</summary>
    public static IReadOnlyList<Found> All => _all.Value.Texts;

    /// <summary>Methods that translate a text which is not written there. It has to come into the list where it is written, with N.</summary>
    public static IReadOnlyList<string> Unknown => _all.Value.Unknown;

    private static (IReadOnlyList<Found>, IReadOnlyList<string>) Gather()
    {
        var texts = new List<Found>(OfWindows());
        var unknown = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var name in new[] { "ClickTrail.Presentation", "ClickTrail.Export", "ClickTrail.Windows", "ClickTrail.Core" })
            OfCode(Path.Combine(AppContext.BaseDirectory, name + ".dll"), texts, unknown);
        return (texts, unknown.ToList());
    }

    // ------------------------------------------------------------------ the windows

    private static IEnumerable<Found> OfWindows()
    {
        var assembly = typeof(TExtension).Assembly;
        using var resources = new ResourceReader(assembly.GetManifestResourceStream(assembly.GetManifestResourceNames().Single(n => n.EndsWith(".g.resources", StringComparison.Ordinal)))!);
        foreach (var (key, content) in resources.Cast<DictionaryEntry>().Select(e => ((string)e.Key, e.Value)).Where(e => e.Item1.EndsWith(".baml", StringComparison.Ordinal)).OrderBy(e => e.Item1, StringComparer.Ordinal))
        {
            // With "values must be strings" the reader goes into templates and dictionaries too.
            using var nodes = new Baml2006Reader((Stream)content!, new XamlReaderSettings { ValuesMustBeString = true, LocalAssembly = assembly });
            var inside = new Stack<bool>();
            bool takes = false;
            while (nodes.Read())
                switch (nodes.NodeType)
                {
                    case XamlNodeType.StartObject: inside.Push(nodes.Type.UnderlyingType == typeof(TExtension)); break;
                    case XamlNodeType.GetObject: inside.Push(false); break;
                    case XamlNodeType.EndObject: inside.Pop(); break;
                    case XamlNodeType.StartMember: takes = inside.Peek(); break;
                    case XamlNodeType.EndMember: takes = false; break;
                    case XamlNodeType.Value when takes: yield return new Found(Path.GetFileNameWithoutExtension(key), (string)nodes.Value); break;
                }
        }
    }

    // ------------------------------------------------------------------ the code

    private readonly record struct Op(int At, OpCode Code, int Operand);

    /// <summary>A text with places for numbers and names, as the compiler puts it together piece by piece.</summary>
    private sealed class Making
    {
        public readonly StringBuilder Key = new();
        public int Places;
        /// <summary>The text that was laid down just before: the one for a single thing.</summary>
        public string? Before;
    }

    private static void OfCode(string file, List<Found> texts, SortedSet<string> unknown)
    {
        using var pe = new PEReader(File.OpenRead(file));
        var data = pe.GetMetadataReader();
        foreach (var handle in data.TypeDefinitions)
        {
            var type = data.GetTypeDefinition(handle);
            var outer = type;
            while (!outer.GetDeclaringType().IsNil) outer = data.GetTypeDefinition(outer.GetDeclaringType());
            string owner = data.GetString(outer.Name).Split('`')[0];
            if (owner is "AppWords" or "AppText" or "LanguageWords") continue;
            foreach (var each in type.GetMethods())
            {
                var method = data.GetMethodDefinition(each);
                if (method.RelativeVirtualAddress == 0) continue;
                var ops = Read(pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes()!);
                OfMethod(data, ops, t => texts.Add(new Found(owner, t)), () => unknown.Add(owner + "." + data.GetString(method.Name)));
            }
        }
    }

    private static void OfMethod(MetadataReader data, List<Op> ops, Action<string> add, Action unknown)
    {
        var making = new Stack<Making>();
        string? Text(int at) => at >= 0 && ops[at].Code == OpCodes.Ldstr ? data.GetUserString((UserStringHandle)MetadataTokens.Handle(ops[at].Operand)) : null;
        void Take(string? text) { if (text is null) unknown(); else add(text); }

        for (int i = 0; i < ops.Count; i++)
        {
            if (ops[i].Code != OpCodes.Call && ops[i].Code != OpCodes.Callvirt && ops[i].Code != OpCodes.Newobj) continue;
            var (type, name, takes) = Called(data, ops[i].Operand);
            if (type == "AppText")
                switch (name)
                {
                    case ".ctor": making.Push(new Making { Before = Text(Begins(ops, i) - 1) }); break;
                    case "AppendLiteral": making.Peek().Key.Append(Text(i - 1)!.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal)); break;
                    case "AppendFormatted": making.Peek().Key.Append('{').Append(making.Peek().Places++).Append('}'); break;
                }
            else if (type is "AppWords" or "LanguageWords" && name is "T" or "N")
                switch (takes)
                {
                    case "String":
                        Take(Text(i - 1));
                        // "T(many ? "..." : "...")": the other text is laid down before a jump to the call.
                        int at = ops[i].At;
                        foreach (int jump in Enumerable.Range(1, ops.Count - 1).Where(k => ops[k].Operand == at && ops[k].Code.FlowControl is FlowControl.Branch or FlowControl.Cond_Branch))
                            Take(ops[jump].Code.FlowControl == FlowControl.Branch ? Text(jump - 1) : null);
                        break;
                    case "AppText" or "IFormatProvider,AppText": add(making.Pop().Key.ToString()); break;
                    case "Int32,String,String": Take(Text(i - 2)); Take(Text(i - 1)); break;
                    case "Int32,String,AppText":
                        var several = making.Pop();
                        Take(several.Before);
                        add(several.Key.ToString());
                        break;
                    case "Int32,AppText,AppText":
                        var many = making.Pop();
                        add(making.Pop().Key.ToString());
                        add(many.Key.ToString());
                        break;
                    default: unknown(); break;
                }
        }
        if (making.Count > 0) unknown();
    }

    /// <summary>Where the making of a text begins: its place is laid down, or the first of its two lengths.</summary>
    private static int Begins(List<Op> ops, int made)
    {
        int at = made - 1, lengths = 0;
        for (; at > made - 12 && at > 0; at--)
            if (ops[at].Code.Name!.StartsWith("ldc.i4", StringComparison.Ordinal) && ++lengths == 2) break;
        return at > 0 && ops[at - 1].Code.Name!.StartsWith("ldloca", StringComparison.Ordinal) ? at - 1 : at;
    }

    private static readonly Dictionary<short, OpCode> Codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (OpCode)f.GetValue(null)!).ToDictionary(c => c.Value);

    private static List<Op> Read(byte[] il)
    {
        var ops = new List<Op>();
        for (int i = 0; i < il.Length;)
        {
            int at = i;
            int value = il[i++];
            if (value == 0xFE) value = 0xFE00 | il[i++];
            var code = Codes[unchecked((short)value)];
            int operand = 0;
            switch (code.OperandType)
            {
                case OperandType.InlineNone: break;
                case OperandType.ShortInlineBrTarget: operand = (sbyte)il[i++] + i; break;
                case OperandType.ShortInlineI or OperandType.ShortInlineVar: operand = il[i++]; break;
                case OperandType.InlineVar: i += 2; break;
                case OperandType.InlineI8 or OperandType.InlineR: i += 8; break;
                case OperandType.InlineBrTarget: operand = BitConverter.ToInt32(il, i) + i + 4; i += 4; break;
                case OperandType.InlineSwitch: i += 4 + 4 * BitConverter.ToInt32(il, i); break;
                default: operand = BitConverter.ToInt32(il, i); i += 4; break;
            }
            ops.Add(new Op(at, code, operand));
        }
        return ops;
    }

    /// <summary>The class and the name of the method that is called, and the kinds of what it takes.</summary>
    private static (string Type, string Name, string Takes) Called(MetadataReader data, int token)
    {
        var handle = MetadataTokens.EntityHandle(token);
        if (handle.Kind == HandleKind.MethodSpecification) handle = data.GetMethodSpecification((MethodSpecificationHandle)handle).Method;
        switch (handle.Kind)
        {
            case HandleKind.MemberReference when data.GetMemberReference((MemberReferenceHandle)handle) is var member && member.Parent.Kind == HandleKind.TypeReference:
                var type = data.GetString(data.GetTypeReference((TypeReferenceHandle)member.Parent).Name);
                return IsOurs(type) ? (type, data.GetString(member.Name), string.Join(",", member.DecodeMethodSignature(Kinds.One, null).ParameterTypes)) : default;
            case HandleKind.MethodDefinition:
                var method = data.GetMethodDefinition((MethodDefinitionHandle)handle);
                var own = data.GetString(data.GetTypeDefinition(method.GetDeclaringType()).Name);
                return IsOurs(own) ? (own, data.GetString(method.Name), string.Join(",", method.DecodeSignature(Kinds.One, null).ParameterTypes)) : default;
            default: return default;
        }
        // The windows' words, those of a guide's language, and a text on its way to either.
        static bool IsOurs(string type) => type is "AppText" or "AppWords" or "LanguageWords";
    }

    /// <summary>The names of kinds, as far as they are needed to tell the forms of T apart.</summary>
    private sealed class Kinds : ISignatureTypeProvider<string, object?>
    {
        public static readonly Kinds One = new();
        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode.ToString();
        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => reader.GetString(reader.GetTypeDefinition(handle).Name);
        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => reader.GetString(reader.GetTypeReference(handle).Name);
        public string GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) => "?";
        public string GetSZArrayType(string elementType) => elementType + "[]";
        public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[,]";
        public string GetByReferenceType(string elementType) => elementType + "&";
        public string GetPointerType(string elementType) => elementType + "*";
        public string GetPinnedType(string elementType) => elementType;
        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;
        public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => genericType;
        public string GetGenericMethodParameter(object? genericContext, int index) => "!!" + index;
        public string GetGenericTypeParameter(object? genericContext, int index) => "!" + index;
        public string GetFunctionPointerType(MethodSignature<string> signature) => "*";
    }
}
