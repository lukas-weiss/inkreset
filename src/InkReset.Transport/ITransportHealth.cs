// SPDX-License-Identifier: EUPL-1.2
// SPDX-FileCopyrightText: 2026 Lukas Weiß
// InkReset: Zustand einer Leitung, die nach einer Stoerung gesperrt bleibt (ADR-020).

namespace InkReset.Transport
{
    // Eine Leitung, die nach einer Stoerung gesperrt ist (USB). Das Netz ist zustandslos und braucht das nicht.
    public interface ITransportHealth
    {
        string BrokenReason { get; }   // null = in Ordnung
    }
}
