// Runs the payload inside the game's own Mono runtime, without starting the game.
// Usage: Host <game folder> <payload.exe> <HudDeclutter.dll>
using System.Runtime.InteropServices;
string game = Path.GetFullPath(args[0]), payload = Path.GetFullPath(args[1]), mod = Path.GetFullPath(args[2]);
string managed = Path.Combine(game, "NuclearOption_Data", "Managed"), core = Path.Combine(game, "BepInEx", "core");
nint lib = NativeLibrary.Load(Path.Combine(game, "MonoBleedingEdge", "EmbedRuntime", "mono-2.0-bdwgc.dll"));
T Get<T>(string n) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(lib, n));
Get<SetDirs>("mono_set_dirs")(managed, Path.Combine(game, "MonoBleedingEdge", "etc"));
Get<SetPath>("mono_set_assemblies_path")(managed + ";" + core);
nint domain = Get<Init>("mono_jit_init_version")("HudDeclutterTests", "v4.0.30319");
// Applying a patch runs the target class's static initialiser, and these two native engine calls only
// exist inside Unity. The values are never used here.
Stub stub = (_, _, _, _) => 1;
foreach (string call in new[] { "UnityEngine.Shader::PropertyToID_Injected", "Unity.Profiling.LowLevel.Unsafe.ProfilerUnsafeUtility::CreateMarker_Injected" })
    Get<AddCall>("mono_add_internal_call")(call, Marshal.GetFunctionPointerForDelegate(stub));
nint assembly = Get<Open>("mono_domain_assembly_open")(domain, payload);
if (assembly == 0) { Console.WriteLine("payload did not load"); return 2; }
int result = Get<Exec>("mono_jit_exec")(domain, assembly, 4, new[] { payload, managed, core, mod });
GC.KeepAlive(stub);
return result;
[UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void SetDirs(string lib, string etc);
[UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void SetPath(string path);
[UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate nint Init(string name, string version);
[UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate nint Open(nint domain, string path);
[UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Exec(nint domain, nint assembly, int argc, string[] argv);
[UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void AddCall(string name, nint function);
[UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate nint Stub(nint a, nint b, nint c, nint d);
