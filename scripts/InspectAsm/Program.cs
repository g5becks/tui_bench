using System.Reflection;
using System.Runtime.Loader;

if (args.Length < 1) return 1;
var dllPath = Path.GetFullPath(args[0]);
var filter = args.Length > 1 ? args[1] : "";
var dir = Path.GetDirectoryName(dllPath)!;

var alc = new AssemblyLoadContext("inspect", isCollectible: true);
Dictionary<string, string>? pkgIndex = null;
alc.Resolving += (ctx, name) =>
{
    var cand = Path.Combine(dir, name.Name + ".dll");
    if (File.Exists(cand)) return ctx.LoadFromAssemblyPath(cand);
    if (pkgIndex == null)
    {
        pkgIndex = new(StringComparer.OrdinalIgnoreCase);
        var root = Path.GetFullPath(".nuget_pkgs");
        if (Directory.Exists(root))
        {
            foreach (var f in Directory.EnumerateFiles(root, "*.dll", SearchOption.AllDirectories))
            {
                if (f.Contains("/lib/net"))
                {
                    var key = Path.GetFileNameWithoutExtension(f);
                    pkgIndex.TryAdd(key, f);
                }
            }
        }
    }
    return pkgIndex.TryGetValue(name.Name!, out var found) ? ctx.LoadFromAssemblyPath(found) : null;
};

var asm = alc.LoadFromAssemblyPath(dllPath);
Type[] types;
try { types = asm.GetTypes(); }
catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray()!; }

foreach (var t in types.Where(t => t.IsPublic && (string.IsNullOrEmpty(filter) || t.FullName!.Contains(filter, StringComparison.OrdinalIgnoreCase))).OrderBy(t => t.FullName).Take(60))
{
    Console.WriteLine($"TYPE {t.FullName}");
    foreach (var c in t.GetConstructors().Take(4))
        Console.WriteLine($"  ctor({string.Join(", ", c.GetParameters().Select(p => p.ParameterType.Name + " " + p.Name))})");
    if (t.IsEnum)
        Console.WriteLine($"  enum: {string.Join(", ", Enum.GetNames(t).Take(40))}");
    foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static).Take(30))
        Console.WriteLine($"  prop {(p.GetGetMethod()?.IsStatic == true ? "static " : "")}{p.PropertyType.Name} {p.Name}");
    foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Take(60))
        if (!m.IsSpecialName)
            Console.WriteLine($"  {(m.IsStatic ? "static " : "")}{m.ReturnType.Name} {m.Name}({string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name + " " + p.Name))})");
}
return 0;
