// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// InkReset: Tests der Modulgrenzen (ADR-021). Der modulare Monolith besteht aus fuenf Projekten; jedes darf nur die
// Module nutzen, die hier stehen. Geprueft wird zweimal: in den gebauten Assemblies (was der Code wirklich nutzt) und in
// den csproj-Dateien (was erlaubt ist). Dazu die Regeln, die ADR-020 an die Grenzen bindet.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace InkReset.Tests
{
    public class ModularityTests
    {
        // Modul -> erlaubte Module. Eine Aenderung hier braucht eine Begruendung im ADR-021.
        static readonly Dictionary<string, string[]> Allowed = new Dictionary<string, string[]>
        {
            ["Shared"] = new string[0],
            ["Transport"] = new[] { "Shared" },
            ["Printers"] = new[] { "Shared", "Transport" },
            ["History"] = new[] { "Shared" },
            ["Maintenance"] = new[] { "Shared", "Transport", "Printers" },
        };

        static readonly Dictionary<string, Assembly> Modules = new Dictionary<string, Assembly>
        {
            ["Shared"] = typeof(Lang).Assembly,
            ["Transport"] = typeof(Snmp).Assembly,
            ["Printers"] = typeof(EpsonPrinter).Assembly,
            ["History"] = typeof(HistoryLog).Assembly,
            ["Maintenance"] = typeof(MaintenanceService).Assembly,
        };

        static string Module(string assemblyName)
        {
            return assemblyName.StartsWith("InkReset.", StringComparison.Ordinal) ? assemblyName.Substring("InkReset.".Length) : null;
        }

        [Fact]
        public static void TestJedesModulIstEineEigeneAssembly()
        {
            Assert.Equal(5, Modules.Values.Distinct().Count(), "fünf Assemblies");
            foreach (var kv in Modules)
            {
                Assert.Equal("InkReset." + kv.Key, kv.Value.GetName().Name, "Assembly-Name");
                Assert.True(kv.Value.GetTypes().Where(t => t.IsPublic).All(t => t.Namespace == "InkReset." + kv.Key), kv.Key + ": öffentliche Typen im Namespace des Moduls");
            }
        }

        [Fact]
        public static void TestModuleNutzenNurErlaubteModule()
        {
            foreach (var kv in Modules)
            {
                var used = kv.Value.GetReferencedAssemblies().Select(a => Module(a.Name)).Where(m => m != null).ToList();
                foreach (string m in used)
                    Assert.True(Allowed[kv.Key].Contains(m), kv.Key + " nutzt " + m + ", erlaubt sind nur: " + string.Join(", ", Allowed[kv.Key]));
            }
        }

        // Die csproj-Dateien nennen genau die erlaubten Module, ohne transitive Verweise. Nur im Quellbaum (unter WSL und
        // in der CI); die Testkopie im Windows-Temp hat keinen.
        [Fact]
        public static void TestProjektdateienNennenGenauDieErlaubtenModule()
        {
            string root = RepoRoot();
            Xunit.Assert.SkipWhen(root == null, "kein Quellbaum neben den Tests");
            foreach (var kv in Allowed)
            {
                string csproj = File.ReadAllText(Path.Combine(root, "src", "InkReset." + kv.Key, "InkReset." + kv.Key + ".csproj"));
                var refs = Regex.Matches(csproj, @"<ProjectReference Include=""\.\.[\\/]InkReset\.(\w+)[\\/]").Select(m => m.Groups[1].Value).OrderBy(s => s).ToList();
                Assert.True(refs.SequenceEqual(kv.Value.OrderBy(s => s)), kv.Key + ": Verweise " + string.Join(", ", refs) + ", erwartet " + string.Join(", ", kv.Value));
                Assert.True(csproj.Contains("<DisableTransitiveProjectReferences>true</DisableTransitiveProjectReferences>"), kv.Key + ": keine transitiven Verweise");
                var friends = Regex.Matches(csproj, @"<InternalsVisibleTo Include=""([\w.]+)""").Select(m => m.Groups[1].Value).ToList();
                // Two exceptions (ADR-021): Printers -> Maintenance (write commands), Transport -> Printers (raw requests)
                var allowedFriends = kv.Key == "Printers" ? new[] { "InkReset.Tests", "InkReset.Maintenance" }
                                   : kv.Key == "Transport" ? new[] { "InkReset.Tests", "InkReset.Printers" } : new[] { "InkReset.Tests" };
                Assert.True(friends.OrderBy(s => s).SequenceEqual(allowedFriends.OrderBy(s => s)), kv.Key + ": Interna nur für " + string.Join(", ", allowedFriends));
            }
        }

        static string RepoRoot()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "InkReset.slnx"))) return d.FullName;
            return null;
        }

        // ---------------------------------------------------------------- Grenzen, an denen ADR-020 haengt

        [Fact]
        public static void TestSchreibbefehleSindNurFuerMaintenanceSichtbar()
        {
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            foreach (string name in new[] { "WriteByte", "TempReset", "WriteOid", "TempResetPayload" })
            {
                var m = typeof(EpsonPrinter).GetMethod(name, all);
                Assert.True(m != null && m.IsAssembly, "EpsonPrinter." + name + " ist internal");
            }
            // Nur die Module, die mit dem Drucker sprechen (Shared und History schreiben Dateien, nie an den Drucker)
            var publicWrites = new[] { "Transport", "Printers", "Maintenance" }.SelectMany(k => Modules[k].GetExportedTypes())
                .Where(t => t != typeof(MaintenanceService))
                .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                .Where(m => m.Name.StartsWith("Write", StringComparison.Ordinal) || m.Name == "TempReset" || m.Name == "Redeem")
                .Select(m => m.DeclaringType.Name + "." + m.Name).ToList();
            Assert.True(publicWrites.Count == 0, "öffentlich schreibt nur MaintenanceService, gefunden: " + string.Join(", ", publicWrites));

            // No raw request from outside Printers: otherwise the GUI could build a write frame itself (reviews of PR #4)
            var rawRequests = typeof(Snmp).GetMethods(all)
                .Where(m => m.Name == "GetValue" || m.Name == "Get" || m.Name == "GetString")
                .Where(m => !m.IsAssembly).Select(m => m.Name).ToList();
            Assert.True(rawRequests.Count == 0, "rohe Anfragen sind internal, gefunden: " + string.Join(", ", rawRequests));
            var model = typeof(EpsonPrinter).GetProperty("Model");
            Assert.True(model.SetMethod != null && !model.SetMethod.IsPublic, "EpsonPrinter.Model von außen nur lesbar");
            var snmp = typeof(EpsonPrinter).GetField("Snmp");
            Assert.True(snmp != null && snmp.IsInitOnly, "EpsonPrinter.Snmp nur lesbar");
        }

        [Fact]
        public static void TestFreigabeEntstehtNurImProbelauf()
        {
            var t = typeof(WriteClearance);
            Assert.True(t.IsSealed, "WriteClearance ist versiegelt");
            Assert.True(t.GetConstructors(BindingFlags.Public | BindingFlags.Instance).Length == 0, "kein öffentlicher Konstruktor");
            foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                Assert.True(p.SetMethod == null || !p.SetMethod.IsPublic, "WriteClearance." + p.Name + " ist von außen nur lesbar");
        }

        [Fact]
        public static void TestSchutzregelnSindNichtOeffentlich()
        {
            // Sperre, Backup-Pruefung und Backup-Format gehoeren zum Ablauf, nicht zur API
            foreach (string name in new[] { "WriteLock", "VerifiedBackup", "Backup" })
            {
                var t = typeof(MaintenanceService).Assembly.GetType("InkReset.Maintenance." + name);
                Assert.True(t != null && !t.IsPublic, name + " ist internal");
            }
        }
    }
}
