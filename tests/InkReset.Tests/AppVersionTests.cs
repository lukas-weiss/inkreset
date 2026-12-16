// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// InkReset: tests of the version shown in the app, InkResetProbe, history and backups (ADR-025).
using Xunit;

namespace InkReset.Tests
{
    public class AppVersionTests
    {
        [Fact]
        public static void TestVersionIstGesetzt()
        {
            Assert.True(!string.IsNullOrWhiteSpace(AppVersion.Informational), "Informational version gesetzt");
            Assert.True(AppVersion.Display.Length > 0 && char.IsDigit(AppVersion.Display[0]), "Anzeige beginnt mit einer Zahl: " + AppVersion.Display);
            Assert.True(AppVersion.Display.IndexOfAny(new[] { ' ', '\t', '\r', '\n' }) < 0, "Anzeige ohne Leerraum");
            Assert.True(AppVersion.Informational.StartsWith(AppVersion.Display.Split('+')[0], System.StringComparison.Ordinal), "Anzeige aus der Informational version");
            Assert.Equal("InkReset " + AppVersion.Display, AppVersion.Program, "Programmname mit Version");
        }

        [Fact]
        public static void TestVersionKuerzen()
        {
            Assert.Equal("1.2.0", AppVersion.Shorten("1.2.0+f24e6adb1c2d3e4f"), "Release ohne Commit");
            Assert.Equal("1.2.0-rc.1", AppVersion.Shorten("1.2.0-rc.1+f24e6adb1c2d3e4f"), "Vorabversion ohne Commit");
            Assert.Equal("0.0.0-dev+f24e6ad", AppVersion.Shorten("0.0.0-dev+f24e6adb1c2d3e4f"), "Dev-Build mit kurzem Commit");
            Assert.Equal("0.0.0-dev+abc", AppVersion.Shorten("0.0.0-dev+abc"), "kurzer Commit bleibt");
            Assert.Equal("0.0.0-dev", AppVersion.Shorten("0.0.0-dev+"), "leerer Commit");
            Assert.Equal("1.2.0", AppVersion.Shorten("1.2.0"), "ohne Commit unverändert");
        }
    }
}
