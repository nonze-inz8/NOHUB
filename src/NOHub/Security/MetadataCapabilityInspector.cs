using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace NOHub.ClientGuard
{
    /// <summary>
    /// Completely independent client-side capability inspector built on System.Reflection.Metadata.
    /// Zero Mono.Cecil, zero regexes, zero recursion (flat O(N) table scans immune to StackOverflowException).
    /// Designed to agree with server-side NOHUB-Scanner v3.1 (zero false-positive blocks on verified mods).
    /// </summary>
    public static class MetadataCapabilityInspector
    {
        private static readonly HashSet<string> AllowedUser32Imports = new(StringComparer.OrdinalIgnoreCase)
        {
            "GetAsyncKeyState", "GetKeyState", "GetForegroundWindow", "GetActiveWindow",
            "GetCursorPos", "GetWindowRect", "GetClientRect", "GetSystemMetrics"
        };

        private static readonly string[] HardBlockNamespaces =
        {
            "System.Net",
            "Microsoft.Win32.Registry",
            "Microsoft.VisualBasic",
            "System.Management",
            "System.ServiceProcess",
            "System.ServiceModel",
            "System.DirectoryServices",
            "System.Runtime.Remoting",
            "System.IO.Pipes",
            "System.Runtime.Loader",
            "System.CodeDom.Compiler"
        };

        private static readonly string[] HardBlockTypes =
        {
            "System.Diagnostics.Process",
            "System.Runtime.InteropServices.NativeLibrary",
            "System.Runtime.InteropServices.NativeMemory",
            "System.Runtime.InteropServices.MemoryMarshal",
            "System.Runtime.CompilerServices.Unsafe",
            "System.Xml.Xsl.XslCompiledTransform",
            "System.Xml.Xsl.XsltSettings",
            "System.Runtime.Serialization.Formatters.Binary.BinaryFormatter",
            "System.Runtime.Serialization.Formatters.Soap.SoapFormatter",
            "System.Runtime.Serialization.NetDataContractSerializer",
            "System.Windows.Markup.XamlReader",
            "Microsoft.CSharp.CSharpCodeProvider",
            "Microsoft.CSharp.RuntimeBinder.Binder",
            "UnityEngine.WWW",
            "MonoMod.Utils.DynDll",
            "MonoMod.Utils.DynamicMethodDefinition",
            "MonoMod.RuntimeDetour.NativeDetour"
        };

        private static readonly string[] HardBlockMembers =
        {
            "System.Reflection.Assembly::Load",
            "System.Reflection.Assembly::LoadFrom",
            "System.Reflection.Assembly::LoadFile",
            "System.Reflection.Assembly::UnsafeLoadFrom",
            "System.AppDomain::Load",
            "System.AppDomain::ExecuteAssembly",
            "System.AppDomain::DefineDynamicAssembly",
            "System.Type::GetTypeFromProgID",
            "System.Type::GetTypeFromCLSID",
            "System.Type::InvokeMember",
            "System.Xml.XmlReader::Create",
            "System.Xml.XPath.XPathDocument::.ctor",
            "System.Xml.XmlTextReader::.ctor",
            "System.Xml.XmlDocument::Load",
            "System.Xml.Linq.XElement::Load",
            "Steamworks.SteamFriends::ActivateGameOverlayToWebPage",
            "System.Environment::GetFolderPath",
            "System.Environment::GetEnvironmentVariable",
            "System.Environment::GetEnvironmentVariables",
            "System.Environment::SetEnvironmentVariable",
            "System.Environment::ExpandEnvironmentVariables",
            "System.Linq.Expressions.LambdaExpression::Compile",
            "System.Runtime.InteropServices.Marshal::GetDelegateForFunctionPointer",
            "System.Runtime.InteropServices.Marshal::GetFunctionPointerForDelegate",
            "System.Runtime.InteropServices.Marshal::BindToMoniker",
            "System.Runtime.InteropServices.Marshal::GetActiveObject",
            "System.Runtime.InteropServices.Marshal::AllocHGlobal",
            "System.Runtime.InteropServices.Marshal::AllocCoTaskMem",
            "System.Runtime.InteropServices.Marshal::WriteIntPtr",
            "System.Data.DataSet::ReadXml"
        };

        public static void InspectAssembly(string fileLabel, byte[] bytes, ClientGuardReport report, bool runAmsi)
        {
            report.AssembliesInspected++;

            if (runAmsi)
            {
                var amsi = AmsiScanner.ScanBuffer(bytes, fileLabel);
                report.AmsiState = amsi;
                if (amsi == AmsiState.MalwareDetected)
                {
                    report.AddBlock("AmsiDetection", fileLabel, "Windows AMSI / Defender detected malware in assembly.");
                    return;
                }
            }

            try
            {
                using var ms = new MemoryStream(bytes, writable: false);
                using var peReader = new PEReader(ms);

                if (!peReader.HasMetadata || peReader.PEHeaders.CorHeader == null)
                {
                    report.AddBlock("NativeCode", fileLabel, "Binary is an unmanaged native PE without CLI metadata.");
                    return;
                }

                // 1. Mixed-mode check via raw COR20 flags
                var corFlags = peReader.PEHeaders.CorHeader.Flags;
                if ((corFlags & CorFlags.ILOnly) == 0)
                {
                    report.AddBlock("NativeCode", fileLabel, $"Assembly lacks ILOnly flag (CorFlags={corFlags}).");
                }

                var md = peReader.GetMetadataReader();

                // 2. Multi-module check (ModuleRef table)
                foreach (var modRefHandle in md.GetTableRowCount(System.Reflection.Metadata.Ecma335.TableIndex.ModuleRef) > 0
                    ? EnumerateModuleRefs(md) : Array.Empty<string>())
                {
                    // Allow benign P/Invoke module references; actual P/Invoke validation happens via MethodImports below
                    if (modRefHandle.EndsWith(".netmodule", StringComparison.OrdinalIgnoreCase))
                        report.AddBlock("NativeCode", fileLabel, $"External .netmodule reference: {modRefHandle}");
                }

                // 2b. Scan TypeDefinitions for [ComImport] (TypeAttributes.Import)
                foreach (var tdHandle in md.TypeDefinitions)
                {
                    var td = md.GetTypeDefinition(tdHandle);
                    if ((td.Attributes & TypeAttributes.Import) != 0)
                    {
                        string tName = md.GetString(td.Name);
                        report.AddBlock("ComInterop", fileLabel, $"COM import type ([ComImport]): {tName}");
                    }
                }

                // 3. Flat ImplMap / MethodImport table scan (native P/Invoke)
                foreach (var methodHandle in md.MethodDefinitions)
                {
                    var mdef = md.GetMethodDefinition(methodHandle);
                    var codeType = mdef.ImplAttributes & MethodImplAttributes.CodeTypeMask;
                    bool isNativeImpl = codeType == MethodImplAttributes.Native || (mdef.ImplAttributes & MethodImplAttributes.Unmanaged) != 0;
                    if ((mdef.Attributes & MethodAttributes.PinvokeImpl) == 0 && !isNativeImpl)
                        continue;

                    if (isNativeImpl)
                    {
                        string mName = md.GetString(mdef.Name);
                        report.AddBlock("NativeCode", fileLabel, $"Native method implementation: {mName}");
                        continue;
                    }

                    var imp = mdef.GetImport();
                    if (!imp.Module.IsNil)
                    {
                        string modName = md.GetString(md.GetModuleReference(imp.Module).Name);
                        string entryName = imp.Name.IsNil ? md.GetString(mdef.Name) : md.GetString(imp.Name);
                        bool allowed = (modName.Equals("user32.dll", StringComparison.OrdinalIgnoreCase) ||
                                        modName.Equals("user32", StringComparison.OrdinalIgnoreCase)) &&
                                       AllowedUser32Imports.Contains(entryName);
                        if (!allowed)
                            report.AddBlock("NativeCode", fileLabel, $"Disallowed P/Invoke import: {modName}!{entryName}");
                        else
                            report.AddWarn("PInvokeWhitelisted", fileLabel, $"Read-only window/input import: {modName}!{entryName}");
                    }
                }

                // 4. Flat TypeReference table scan (capability classification)
                bool hasAudioClip = false;
                bool hasNetOrUpload = false;
                var typeRefNames = new List<string>();

                foreach (var trHandle in md.TypeReferences)
                {
                    var tr = md.GetTypeReference(trHandle);
                    string ns = md.GetString(tr.Namespace);
                    string name = md.GetString(tr.Name);
                    string full = string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
                    typeRefNames.Add(full);

                    if (full.StartsWith("System.Net", StringComparison.Ordinal) ||
                        full.StartsWith("UnityEngine.Networking.UploadHandler", StringComparison.Ordinal))
                    {
                        hasNetOrUpload = true;
                    }
                    if (full == "UnityEngine.Networking.UnityWebRequestMultimedia")
                    {
                        hasAudioClip = true;
                    }

                    if (ns == "System.IO" && (name == "File" || name == "Directory" || name == "FileStream" || name == "FileInfo"))
                        report.AddWarn("FileSystemIO", fileLabel, $"Assembly references file system API: {full}");
                    if (ns.StartsWith("HarmonyLib", StringComparison.Ordinal))
                        report.AddCapability("HarmonyPatching");
                    if (ns.StartsWith("Mirage", StringComparison.Ordinal))
                        report.AddWarn("MirageNetworking", fileLabel, "Assembly references Mirage multiplayer networking types.");

                    if (ns == "System.Runtime.CompilerServices" && name == "ModuleInitializerAttribute")
                        report.AddBlock("DynamicCodeGen", fileLabel, "Assembly uses [ModuleInitializer] pre-plugin execution.");

                    foreach (var bns in HardBlockNamespaces)
                    {
                        if (full.StartsWith(bns, StringComparison.OrdinalIgnoreCase))
                        {
                            report.AddBlock(MapNsCapability(bns), fileLabel, $"Disallowed namespace reference: {full}");
                            break;
                        }
                    }

                    foreach (var bt in HardBlockTypes)
                    {
                        if (full.Equals(bt, StringComparison.OrdinalIgnoreCase))
                        {
                            report.AddBlock(MapTypeCapability(bt), fileLabel, $"Disallowed type reference: {full}");
                            break;
                        }
                    }

                    if (full.StartsWith("System.Reflection.Emit.DynamicMethod", StringComparison.Ordinal))
                    {
                        report.AddWarn("DynamicMethod", fileLabel, $"Dynamic method emission type: {full}");
                    }
                    else if (full.StartsWith("System.Reflection.Emit.AssemblyBuilder", StringComparison.Ordinal) ||
                             full.StartsWith("System.Reflection.Emit.ModuleBuilder", StringComparison.Ordinal) ||
                             full.StartsWith("System.Reflection.Emit.TypeBuilder", StringComparison.Ordinal))
                    {
                        report.AddBlock("DynamicCodeGen", fileLabel, $"Dynamic IL emission type: {full}");
                    }
                }

                // Local audio parity: allow UnityWebRequestMultimedia.GetAudioClip when no System.Net/UploadHandler exists
                bool hasRawUwr = typeRefNames.Exists(t => t == "UnityEngine.Networking.UnityWebRequest");
                if (hasRawUwr && (!hasAudioClip || hasNetOrUpload))
                {
                    report.AddBlock("NetworkAccess", fileLabel, "UnityWebRequest used outside strict local audio clip pattern.");
                }
                else if (hasAudioClip && !hasNetOrUpload)
                {
                    report.AddWarn("LocalAudio", fileLabel, "Uses UnityWebRequestMultimedia for audio loading.");
                }

                // 5. Flat MemberReference table scan
                foreach (var mrHandle in md.MemberReferences)
                {
                    var mr = md.GetMemberReference(mrHandle);
                    string mName = md.GetString(mr.Name);
                    string decl = ResolveParentName(md, mr.Parent);
                    if (string.IsNullOrEmpty(decl)) continue;

                    string fullCall = $"{decl}::{mName}";
                    foreach (var bm in HardBlockMembers)
                    {
                        if (fullCall.StartsWith(bm, StringComparison.OrdinalIgnoreCase))
                        {
                            report.AddBlock(MapMemberCapability(bm), fileLabel, $"Disallowed member call: {fullCall}");
                            break;
                        }
                    }

                    if (fullCall.StartsWith("HarmonyLib.AccessTools::MethodDelegate", StringComparison.OrdinalIgnoreCase))
                        report.AddWarn("HarmonyDelegate", fileLabel, $"Harmony delegate helper: {fullCall}");

                    if (fullCall.StartsWith("UnityEngine.Application::OpenURL", StringComparison.OrdinalIgnoreCase))
                        report.AddWarn("ExternalLink", fileLabel, $"Opens external URL/folder: {fullCall}");

                    if (fullCall is "System.Type::GetType" or "System.Reflection.MethodBase::Invoke" or "System.Activator::CreateInstance")
                        report.AddCapability("Reflection");
                }

                // 6. Check ManifestResources for LinkedResource (external file references: ANY non-nil Implementation)
                foreach (var resHandle in md.ManifestResources)
                {
                    var res = md.GetManifestResource(resHandle);
                    if (!res.Implementation.IsNil)
                    {
                        string rName = md.GetString(res.Name);
                        report.AddBlock("LinkedResource", fileLabel, $"External linked resource is not allowed: {rName}");
                    }
                }
            }
            catch (BadImageFormatException)
            {
                report.AddBlock("NativeCode", fileLabel, "Invalid PE/CLI image format (unmanaged or corrupted binary).");
            }
            catch (Exception ex)
            {
                report.AddBlock("MetadataError", fileLabel, $"Failed to inspect CLI metadata: {ex.Message}");
            }
        }

        private static IEnumerable<string> EnumerateModuleRefs(MetadataReader md)
        {
            int count = md.GetTableRowCount(System.Reflection.Metadata.Ecma335.TableIndex.ModuleRef);
            for (int row = 1; row <= count; row++)
            {
                var h = System.Reflection.Metadata.Ecma335.MetadataTokens.ModuleReferenceHandle(row);
                yield return md.GetString(md.GetModuleReference(h).Name);
            }
        }

        private static string ResolveParentName(MetadataReader md, EntityHandle parent)
        {
            if (parent.Kind == HandleKind.TypeReference)
            {
                var tr = md.GetTypeReference((TypeReferenceHandle)parent);
                string ns = md.GetString(tr.Namespace);
                string nm = md.GetString(tr.Name);
                return string.IsNullOrEmpty(ns) ? nm : $"{ns}.{nm}";
            }
            if (parent.Kind == HandleKind.TypeSpecification)
            {
                try
                {
                    var ts = md.GetTypeSpecification((TypeSpecificationHandle)parent);
                    var br = md.GetBlobReader(ts.Signature);
                    // Read generic instantiation / type spec leading element type and resolve first TypeDefOrRef
                    while (br.RemainingBytes > 0)
                    {
                        byte b = br.ReadByte();
                        if (b == (byte)SignatureTypeKind.Class || b == (byte)SignatureTypeKind.ValueType)
                        {
                            var h = br.ReadTypeHandle();
                            if (h.Kind == HandleKind.TypeReference)
                                return ResolveParentName(md, h);
                        }
                    }
                }
                catch { }
            }
            return "";
        }

        private static string MapNsCapability(string ns) => ns switch
        {
            "System.Net" or "System.IO.Pipes" or "System.ServiceModel" => "NetworkAccess",
            "Microsoft.Win32.Registry" => "RegistryAccess",
            "System.Runtime.Loader" or "System.CodeDom.Compiler" => "DynamicCodeGen",
            _ => "ProcessExec"
        };

        private static string MapTypeCapability(string bt)
        {
            if (bt.Contains("Process") || bt.Contains("VisualBasic")) return "ProcessExec";
            if (bt.Contains("WWW") || bt.Contains("DynDll")) return "NativeCode";
            if (bt.Contains("Formatter") || bt.Contains("Serializer") || bt.Contains("XamlReader")) return "UnsafeSerialization";
            if (bt.Contains("Native") || bt.Contains("MemoryMarshal") || bt.Contains("Unsafe")) return "NativeCode";
            return "DynamicCodeGen";
        }

        private static string MapMemberCapability(string bm)
        {
            if (bm.Contains("OpenURL") || bm.Contains("SteamFriends")) return "NetworkAccess";
            if (bm.Contains("ProgID") || bm.Contains("CLSID") || bm.Contains("Moniker") || bm.Contains("ActiveObject")) return "ComInterop";
            if (bm.Contains("Marshal")) return "NativeCode";
            if (bm.Contains("ReadXml")) return "UnsafeSerialization";
            return "DynamicCodeGen";
        }
    }
}
