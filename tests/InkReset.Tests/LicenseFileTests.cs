// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// Licence checks (ADR-023): every package that ends up in the executables is named in THIRD-PARTY-NOTICES.txt, and
// every own source file carries the SPDX header. Only in the source tree (WSL and CI); the test copy in the Windows
// temp folder has none.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace InkReset.Tests
{
    public class LicenseFileTests
    {
        [Fact]
        public static void TestEveryShippedPackageIsInTheThirdPartyNotices()
        {
            string root = RepoRoot();
            Xunit.Assert.SkipWhen(root == null, "kein Quellbaum neben den Tests");
            string notices = File.ReadAllText(Path.Combine(root, "THIRD-PARTY-NOTICES.txt"));
            var packages = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string exe in new[] { "InkReset", "InkReset.Probe" })
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "src", exe, "packages.lock.json")));
                foreach (var target in doc.RootElement.GetProperty("dependencies").EnumerateObject())
                {
                    foreach (var dep in target.Value.EnumerateObject())
                    {
                        // Own modules are projects; the trimming tasks run at build time only and are not shipped
                        if (dep.Value.GetProperty("type").GetString() == "Project") continue;
                        if (dep.Name == "Microsoft.NET.ILLink.Tasks") continue;
                        packages.Add(dep.Name);
                    }
                }
            }
            Assert.True(packages.Count > 0, "keine Pakete in den Lock-Dateien gefunden");
            foreach (string p in packages)
                Assert.True(notices.Contains(p, StringComparison.Ordinal), p + " fehlt in THIRD-PARTY-NOTICES.txt");
        }

        [Fact]
        public static void TestEveryOwnSourceFileHasTheSpdxHeader()
        {
            string root = RepoRoot();
            Xunit.Assert.SkipWhen(root == null, "kein Quellbaum neben den Tests");
            var files = new[] { "src", "tests", "tools" }
                .SelectMany(d => Directory.EnumerateFiles(Path.Combine(root, d), "*", SearchOption.AllDirectories))
                .Append(Path.Combine(root, "build.sh"))
                .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".sh", StringComparison.Ordinal) || f.EndsWith(".ps1", StringComparison.Ordinal))
                .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(part => part == "bin" || part == "obj"))
                .ToList();
            Assert.True(files.Count > 20, "zu wenige Quelldateien gefunden: " + files.Count);
            foreach (string f in files)
            {
                var head = File.ReadLines(f).Take(4).ToList();
                Assert.True(head.Any(l => l.EndsWith("SPDX-License-Identifier: EUPL-1.2", StringComparison.Ordinal)), f + ": SPDX-License-Identifier fehlt");
                Assert.True(head.Any(l => l.Contains("SPDX-FileCopyrightText: ", StringComparison.Ordinal)), f + ": SPDX-FileCopyrightText fehlt");
            }
        }

        static string RepoRoot()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "InkReset.slnx"))) return d.FullName;
            return null;
        }
    }
}
