// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// InkReset: the version of this build, as the release workflow stamped it from the Git tag (ADR-025).
using System;
using System.Reflection;

namespace InkReset.Shared
{
    // Every module is built with the same Version (Directory.Build.props, or -p:Version from build.sh), so the version
    // of this assembly is the version of the whole executable. The .NET SDK appends the commit to the informational
    // version (SourceRevisionId), e.g. "1.2.0+f24e6ad…" or "0.0.0-dev+f24e6ad…".
    public static class AppVersion
    {
        // Full informational version, including the whole commit hash
        public static string Informational { get; } = Read();

        // For display: a release without the commit (its tag names it), a dev build with the short commit
        public static string Display { get; } = Shorten(Informational);

        // Who wrote a history entry or a backup, e.g. "InkReset 1.2.0"
        public static string Program
        {
            get { return "InkReset " + Display; }
        }

        static string Read()
        {
            var a = typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
            return a == null || string.IsNullOrWhiteSpace(a.InformationalVersion) ? "0.0.0-dev" : a.InformationalVersion.Trim();
        }

        internal static string Shorten(string informational)
        {
            int plus = informational.IndexOf('+');
            if (plus < 0) return informational;
            string version = informational.Substring(0, plus), commit = informational.Substring(plus + 1);
            if (!version.EndsWith("-dev", StringComparison.Ordinal) || commit.Length == 0) return version;
            return version + "+" + (commit.Length > 7 ? commit.Substring(0, 7) : commit);
        }
    }
}
