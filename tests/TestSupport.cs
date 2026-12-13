// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// Gemeinsame Hilfen der Testprojekte: Asserts mit deutschen Meldungen (wie vor der Umstellung auf xUnit) und
// temporaere Ordner, die nach dem Testlauf geloescht werden.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

// Die Tests teilen sich statischen Zustand (Sprache, Datenordner des Simulators): nacheinander ausfuehren
[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]
[assembly: AssemblyFixture(typeof(InkReset.Tests.TempDirs))]

namespace InkReset.Tests
{
    // Temporaere Ordner der Tests, am Ende des Laufs wieder geloescht
    public sealed class TempDirs : IDisposable
    {
        static readonly List<string> Dirs = new List<string>();

        public static string New()
        {
            string d = Path.Combine(Path.GetTempPath(), "inkreset-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            lock (Dirs) Dirs.Add(d);
            return d;
        }

        public void Dispose()
        {
            lock (Dirs)
            {
                foreach (var d in Dirs)
                    try { Directory.Delete(d, true); } catch (Exception) { }
                Dirs.Clear();
            }
        }
    }

    // Bewusst eigene Asserts statt Xunit.Assert: Jede Pruefung nennt auf Deutsch, was erwartet war
    static class Assert
    {
        public static void True(bool cond, string msg) { if (!cond) throw new Xunit.Sdk.XunitException(msg); }
        public static void Equal<T>(T expected, T actual, string what)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new Xunit.Sdk.XunitException(what + ": erwartet <" + expected + ">, war <" + actual + ">");
        }
        public static void Bytes(byte[] expected, byte[] actual, string what)
        {
            if (!expected.SequenceEqual(actual))
                throw new Xunit.Sdk.XunitException(what + ": erwartet " + BitConverter.ToString(expected) + ", war " + BitConverter.ToString(actual));
        }
        public static void Throws<TEx>(Action a, string what) where TEx : Exception
        {
            try { a(); }
            catch (TEx) { return; }
            catch (Exception e) { throw new Xunit.Sdk.XunitException(what + ": falsche Ausnahme " + e.GetType().Name); }
            throw new Xunit.Sdk.XunitException(what + ": keine Ausnahme");
        }
    }
}
