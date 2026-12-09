using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace LocSuite.I2Migrator.Editor.Tests
{
    /// <summary>
    /// Guard tests enforcing the package's hard architectural rules:
    /// Editor-only assemblies, zero compile-time I2 dependency, and no idle
    /// EditorApplication.update polling.
    /// </summary>
    public sealed class AssemblyGuardTests
    {
        private const string EditorAssemblyName = "LocSuite.I2Migrator.Editor";

        [Test]
        public void EditorAssembly_IsLoaded()
        {
            Assembly assembly = FindAssembly(EditorAssemblyName);
            Assert.NotNull(assembly, "Assembly '" + EditorAssemblyName + "' is not loaded.");
        }

        [Test]
        public void EditorAssembly_DoesNotReferenceI2()
        {
            Assembly assembly = FindAssembly(EditorAssemblyName);
            Assert.NotNull(assembly, "Assembly '" + EditorAssemblyName + "' is not loaded.");

            List<string> offenders = new List<string>();
            foreach (AssemblyName reference in assembly.GetReferencedAssemblies())
            {
                string name = reference.Name ?? string.Empty;
                if (IsI2AssemblyName(name))
                {
                    offenders.Add(name);
                }
            }

            Assert.IsEmpty(offenders,
                "Assembly '" + EditorAssemblyName + "' references I2 assemblies: " + string.Join(", ", offenders));
        }

        [Test]
        public void NoLocSuiteType_IsRegisteredOnEditorApplicationUpdate()
        {
            foreach (Delegate callback in GetEditorUpdateCallbacks())
            {
                MethodInfo method = callback.Method;
                Type declaringType = method != null ? method.DeclaringType : null;
                if (declaringType == null)
                {
                    continue;
                }

                string assemblyName = declaringType.Assembly.GetName().Name ?? string.Empty;
                Assert.IsFalse(
                    assemblyName.StartsWith("LocSuite.I2Migrator", StringComparison.OrdinalIgnoreCase),
                    "Type '" + declaringType.FullName + "' from assembly '" + assemblyName +
                    "' is registered on EditorApplication.update. The package must not idle-poll the editor loop.");
            }
        }

        [Test]
        public void NoLocSuiteType_IsRegisteredOnEditorApplicationUpdate_DetectsTemporarySubscription()
        {
            // Positive control: prove the reflection inspector actually sees
            // EditorApplication.update subscribers at runtime before trusting
            // the negative guard above.
            EditorApplication.update += OnTemporaryUpdateProbe;
            try
            {
                bool detected = GetEditorUpdateCallbacks().Any(callback =>
                    callback.Method != null &&
                    callback.Method.Name == nameof(OnTemporaryUpdateProbe) &&
                    callback.Method.DeclaringType == typeof(AssemblyGuardTests));

                Assert.IsTrue(detected,
                    "Reflection over EditorApplication.update did not detect a temporary subscription; " +
                    "the idle-polling guard cannot be trusted.");
            }
            finally
            {
                EditorApplication.update -= OnTemporaryUpdateProbe;
            }
        }

        [Test]
        public void AllPackageAsmdefs_AreEditorOnly()
        {
            string packageRoot = ResolvePackageRoot();

            string[] asmdefPaths = Directory.GetFiles(packageRoot, "*.asmdef", SearchOption.AllDirectories);
            Assert.IsNotEmpty(asmdefPaths, "No .asmdef files found under " + packageRoot);

            bool foundEditorAsmdef = false;
            foreach (string path in asmdefPaths)
            {
                AsmdefDescriptor descriptor = ParseAsmdef(path);
                Assert.NotNull(descriptor.includePlatforms,
                    "asmdef '" + path + "' has no includePlatforms; it would compile for all platforms.");
                Assert.IsNotEmpty(descriptor.includePlatforms,
                    "asmdef '" + path + "' has an empty includePlatforms; it would compile for all platforms.");
                foreach (string platform in descriptor.includePlatforms)
                {
                    Assert.AreEqual("Editor", platform,
                        "asmdef '" + path + "' includes platform '" + platform +
                        "'; all package assemblies must be Editor-only.");
                }

                if (string.Equals(descriptor.name, EditorAssemblyName, StringComparison.Ordinal))
                {
                    foundEditorAsmdef = true;
                }
            }

            Assert.IsTrue(foundEditorAsmdef,
                "asmdef for '" + EditorAssemblyName + "' was not found under " + packageRoot);
        }

        [Test]
        public void AllPackageSources_CompileOnlyIntoEditorAssemblies()
        {
            Assembly editorAssembly = FindAssembly(EditorAssemblyName);
            Assert.NotNull(editorAssembly, "Assembly '" + EditorAssemblyName + "' is not loaded.");

            string packageRoot = ResolvePackageRoot();
            string packagePrefix = packageRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                                   + Path.DirectorySeparatorChar;

            foreach (UnityEditor.Compilation.AssembliesType assembliesType in new[]
                     {
                         UnityEditor.Compilation.AssembliesType.Player,
                         UnityEditor.Compilation.AssembliesType.PlayerWithoutTestAssemblies
                     })
            {
                foreach (UnityEditor.Compilation.Assembly assembly in
                         UnityEditor.Compilation.CompilationPipeline.GetAssemblies(assembliesType))
                {
                    foreach (string sourceFile in assembly.sourceFiles)
                    {
                        string fullPath = Path.GetFullPath(sourceFile);
                        Assert.IsFalse(
                            fullPath.StartsWith(packagePrefix, StringComparison.OrdinalIgnoreCase),
                            "Player assembly '" + assembly.name + "' (" + assembliesType +
                            ") compiles package source file '" + sourceFile +
                            "'; package code must be Editor-only.");
                    }
                }
            }

            UnityEditor.Compilation.Assembly editorCompilation =
                UnityEditor.Compilation.CompilationPipeline.GetAssemblies(UnityEditor.Compilation.AssembliesType.Editor)
                    .FirstOrDefault(a => string.Equals(a.name, EditorAssemblyName, StringComparison.Ordinal));
            Assert.NotNull(editorCompilation,
                "CompilationPipeline did not report assembly '" + EditorAssemblyName + "' for the Editor.");

            List<string> referenceNames = new List<string>();
            foreach (UnityEditor.Compilation.Assembly reference in editorCompilation.assemblyReferences)
            {
                if (reference != null && reference.name != null)
                {
                    referenceNames.Add(reference.name);
                }
            }
            foreach (string compiledReference in editorCompilation.compiledAssemblyReferences)
            {
                if (!string.IsNullOrEmpty(compiledReference))
                {
                    referenceNames.Add(Path.GetFileNameWithoutExtension(compiledReference));
                }
            }

            List<string> i2References = referenceNames
                .Where(IsI2AssemblyName)
                .ToList();
            Assert.IsEmpty(i2References,
                "Assembly '" + EditorAssemblyName + "' references I2 assemblies via CompilationPipeline: " +
                string.Join(", ", i2References));
        }

        private static void OnTemporaryUpdateProbe()
        {
        }

        private static bool IsI2AssemblyName(string name)
        {
            return name != null &&
                   (name.StartsWith("I2", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "I2Localization", StringComparison.OrdinalIgnoreCase));
        }

        private static Assembly FindAssembly(string name)
        {
            Assembly assembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => string.Equals(a.GetName().Name, name, StringComparison.OrdinalIgnoreCase));
            if (assembly == null)
            {
                try
                {
                    assembly = Assembly.Load(name);
                }
                catch (Exception)
                {
                    assembly = null;
                }
            }

            return assembly;
        }

        private static IEnumerable<Delegate> GetEditorUpdateCallbacks()
        {
            FieldInfo field = FindEditorUpdateField();
            Delegate del = field.GetValue(null) as Delegate;
            return del != null ? del.GetInvocationList() : Enumerable.Empty<Delegate>();
        }

        private static FieldInfo FindEditorUpdateField()
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            FieldInfo field = typeof(EditorApplication).GetField("update", flags) ??
                              typeof(EditorApplication).GetField("<update>k__BackingField", flags);
            if (field == null)
            {
                field = typeof(EditorApplication).GetFields(flags)
                    .FirstOrDefault(f => typeof(MulticastDelegate).IsAssignableFrom(f.FieldType) &&
                                         f.Name.IndexOf("update", StringComparison.OrdinalIgnoreCase) >= 0);
            }

            Assert.IsNotNull(field,
                "Could not locate the EditorApplication.update backing field via reflection; " +
                "the idle-polling guard cannot verify subscriptions.");
            return field;
        }

        private static string ResolvePackageRoot()
        {
            Assembly editorAssembly = FindAssembly(EditorAssemblyName);
            Assert.NotNull(editorAssembly,
                "Assembly '" + EditorAssemblyName + "' is not loaded; cannot resolve package root.");

            UnityEditor.PackageManager.PackageInfo packageInfo =
                UnityEditor.PackageManager.PackageInfo.FindForAssembly(editorAssembly);
            Assert.NotNull(packageInfo,
                "PackageInfo.FindForAssembly returned null for assembly '" + EditorAssemblyName +
                "'; the package root cannot be verified.");
            Assert.IsTrue(Directory.Exists(packageInfo.resolvedPath),
                "Package resolvedPath does not exist: " + packageInfo.resolvedPath);

            return packageInfo.resolvedPath;
        }

        private static AsmdefDescriptor ParseAsmdef(string path)
        {
            AsmdefDescriptor descriptor;
            try
            {
                descriptor = JsonUtility.FromJson<AsmdefDescriptor>(File.ReadAllText(path));
            }
            catch (Exception ex)
            {
                Assert.Fail("Failed to parse asmdef '" + path + "': " + ex.Message);
                return null;
            }

            Assert.NotNull(descriptor, "Failed to parse asmdef '" + path + "'.");
            return descriptor;
        }

        [Serializable]
        private sealed class AsmdefDescriptor
        {
            public string name;
            public string[] includePlatforms;
        }
    }
}
