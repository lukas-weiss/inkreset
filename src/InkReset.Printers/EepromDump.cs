// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// Read-only dump of the EEPROM, for measurements on the real printer (InkResetProbe --dump). Never writes.
using System;
using System.IO;
using System.Text;

namespace InkReset.Printers
{
    public static class EepromDump
    {
        // Reads every address from 'from' to 'to' and returns a table, 16 bytes per row, in hex and decimal.
        // An address the printer does not answer is shown as "--". A transport that stops sending (NotSentException,
        // e.g. a locked USB session) or any other error ends the dump; the rows read so far are kept.
        public static string ToText(Func<int, byte> read, int from, int to)
        {
            if (from < 0 || to > 0xFFFF || from > to) throw new ArgumentOutOfRangeException(nameof(from));
            var hex = new StringBuilder();
            var dec = new StringBuilder();
            int unreadable = 0;
            string stopped = null;
            for (int row = from - from % 16; row <= to && stopped == null; row += 16)
            {
                hex.Append(row.ToString("X4")).Append(':');
                dec.Append(row.ToString().PadLeft(5)).Append(':');
                for (int a = row; a < row + 16; a++)
                {
                    if (a < from || a > to || stopped != null) { hex.Append("   "); dec.Append("    "); continue; }
                    try
                    {
                        byte b = read(a);
                        hex.Append(' ').Append(b.ToString("X2"));
                        dec.Append(' ').Append(b.ToString().PadLeft(3));
                    }
                    catch (NotSentException e) { stopped = a + ": " + e.Message; hex.Append(" !!"); dec.Append("  !!"); }
                    catch (IOException) { unreadable++; hex.Append(" --"); dec.Append("  --"); }
                    // Anything else (e.g. a transport timeout of another type) ends the dump too; the rows read so far are kept
                    catch (Exception e) { stopped = a + ": " + e.GetType().Name + ": " + e.Message; hex.Append(" !!"); dec.Append("  !!"); }
                }
                hex.AppendLine();
                dec.AppendLine();
            }
            var sb = new StringBuilder();
            sb.AppendLine("EEPROM " + from + " to " + to + " (hex)");
            sb.Append(hex);
            sb.AppendLine();
            sb.AppendLine("EEPROM " + from + " to " + to + " (decimal)");
            sb.Append(dec);
            if (unreadable > 0) sb.AppendLine(unreadable + " address(es) not readable (--).");
            if (stopped != null) sb.AppendLine("Stopped at address " + stopped);
            return sb.ToString();
        }
    }
}
