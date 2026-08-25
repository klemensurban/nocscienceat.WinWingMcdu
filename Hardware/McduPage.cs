// Copyright (c) 2026 Klemens Urban <klemens.urban@outlook.com>
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;

namespace nocscienceat.WinWingMcdu.Hardware;

/// <summary>
/// In-memory representation of the 14×24 MCDU character display.
/// Each cell holds a character, color, and font size.
/// </summary>
internal sealed class McduPage
{
    public McduChar[,] Cells { get; } = new McduChar[McduConstants.PageLines, McduConstants.CharsPerLine];
    public int VertSlewKeys { get; set; }

    /// <summary>Per-line dirty flags — set when any cell in the line changes.</summary>
    private readonly bool[] _lineDirty = new bool[McduConstants.PageLines];

    /// <summary>True if any line is dirty since the last <see cref="Encode"/> call.</summary>
    public bool IsDirty { get; private set; }

    /// <summary>Forces all lines dirty so the next <see cref="Encode"/> produces a full page.</summary>
    public void ForceDirty()
    {
        for (int i = 0; i < _lineDirty.Length; i++)
            _lineDirty[i] = true;
        IsDirty = true;
    }

    public void SetCell(int line, int col, char ch, McduColor color, bool smallFont)
    {
        ref var cell = ref Cells[line, col];
        if (cell.Char == ch && cell.Color == color && cell.SmallFont == smallFont)
            return;

        cell = new McduChar(ch, color, smallFont);
        _lineDirty[line] = true;
        IsDirty = true;
    }

    public void Clear()
    {
        Array.Clear(Cells);
        for (int line = 0; line < McduConstants.PageLines; line++)
        {
            for (int col = 0; col < McduConstants.CharsPerLine; col++)
                Cells[line, col] = new McduChar(' ', McduColor.White, false);
            _lineDirty[line] = true;
        }
        IsDirty = true;
    }

    /// <summary>
    /// Encodes the entire page into the wire format for the display controller.
    /// Returns a flat byte buffer ready to be chunked into 0xF2 packets.
    /// Clears dirty flags after encoding.
    /// </summary>
    public byte[] Encode()
    {
        // Estimate: each char produces 2 (color) + 1..3 (char) bytes.
        // Worst case: 5 bytes × 14 × 24 = 1,680 bytes.
        var buf = new List<byte>(1700);

        for (int line = 0; line < McduConstants.PageLines; line++)
        {
            for (int col = 0; col < McduConstants.CharsPerLine; col++)
            {
                ref readonly var cell = ref Cells[line, col];
                EncodeChar(buf, cell, line, col);
            }
        }

        // Clear dirty state
        Array.Clear(_lineDirty);
        IsDirty = false;

        return [.. buf];
    }

    private void EncodeChar(List<byte> buf, in McduChar cell, int line, int col)
    {
        // Color/font: 2 bytes little-endian
        ushort colorValue = McduConstants.ColorValues[(int)cell.Color];
        if (cell.SmallFont)
            colorValue += McduConstants.SmallFontOffset;

        buf.Add((byte)(colorValue & 0xFF));
        buf.Add((byte)(colorValue >> 8));

        char ch = cell.Char;

        // VertSlew arrows on scratchpad line positions 22-23
        if (line == McduConstants.PageLines - 1)
        {
            if (col == McduConstants.CharsPerLine - 2 && VertSlewKeys is 1 or 2)
            {
                buf.Add(0xE2); buf.Add(0x86); buf.Add(0x91); // ?
                return;
            }
            if (col == McduConstants.CharsPerLine - 1 && VertSlewKeys is 1 or 3)
            {
                buf.Add(0xE2); buf.Add(0x86); buf.Add(0x93); // ?
                return;
            }
        }

        // Special character substitutions
        switch (ch)
        {
            case '#':
                buf.Add(0xE2); buf.Add(0x98); buf.Add(0x90); // ?
                break;
            case '<':
                buf.Add(0xE2); buf.Add(0x86); buf.Add(0x90); // ?
                break;
            case '>':
                buf.Add(0xE2); buf.Add(0x86); buf.Add(0x92); // ?
                break;
            case '`':
                buf.Add(0xC2); buf.Add(0xB0); // °
                break;
            default:
                buf.Add((byte)ch);
                break;
        }
    }
}

/// <summary>A single character cell on the MCDU display.</summary>
internal record struct McduChar(char Char, McduColor Color, bool SmallFont)
{
    public static readonly McduChar Empty = new(' ', McduColor.White, false);
}
