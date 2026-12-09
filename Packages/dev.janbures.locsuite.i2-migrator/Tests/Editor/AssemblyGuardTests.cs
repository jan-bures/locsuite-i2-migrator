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
        private const string PackageRootRelative = "Packages/dev.janbures.locsuite.i2-migrator";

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
                if (name.StartsWith("I2", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "I2Localization", StringComparison.OrdinalIgnoreCase))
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
        public void AllPackageAsmdefs_AreEditorOnly()
        {
            string packageRoot = ResolvePackageRoot();
            Assert.IsTrue(Directory.Exists(packageRoot),
                "Package directory not found: " + packageRoot);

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
            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            FieldInfo field = typeof(EditorApplication).GetField("update", flags) ??
                              typeof(EditorApplication).GetField("<update>k__BackingField", flags);
            if (field == null)
            {
                field = typeof(EditorApplication).GetFields(flags)
                    .FirstOrDefault(f => typeof(MulticastDelegate).IsAssignableFrom(f.FieldType) &&
                                         f.Name.IndexOf("update", StringComparison.OrdinalIgnoreCase) >= 0);
            }

            Delegate del = field != null ? field.GetValue(null) as Delegate : null;
            return del != null ? del.GetInvocationList() : Enumerable.Empty<Delegate>();
        }

        private static string ResolvePackageRoot()
        {
            string packageRoot = Path.GetFullPath(PackageRootRelative);
            if (!Directory.Exists(packageRoot))
            {
                packageRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", PackageRootRelative));
            }

            return packageRoot;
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
