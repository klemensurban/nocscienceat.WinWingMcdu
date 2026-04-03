// Copyright (c) 2026 Klemens Urban <klemens.urban@outlook.com>
// SPDX-License-Identifier: GPL-3.0-only

namespace nocscienceat.WinWingMcdu.Hardware;

/// <summary>
/// Composes the MCDU display page from per-color ToLiss dataref layers.
/// Each dataref update writes a single character into the appropriate layer.
/// After updates, <see cref="Compose"/> merges all layers into the final <see cref="McduPage"/>.
/// 
/// All access must be from the panel work queue — no locking needed.
/// </summary>
public sealed class McduDisplayComposer
{
    private readonly McduPage _page = new();

    // Per-character layer buffers: [line, col] ? (charValue, color, smallFont)
    // Only non-zero characters participate in composition.
    // We store raw int values from datarefs (0 = empty/transparent).
    private readonly Dictionary<string, int[]> _layers = new();

    // ========================================================================
    // Dataref layer definitions — one entry per ToLiss MCDU color/line/font combination.
    // Each entry: (datarefBaseName, displayLine, color, smallFont)
    // ========================================================================

    public record struct LayerDef(string DataRefBase, int DisplayLine, char ColorChar, bool SmallFont);

    private static readonly LayerDef[] _layerDefs = BuildLayerDefs();

    /// <summary>Gets all layer definitions for subscription registration.</summary>
    public static IReadOnlyList<LayerDef> LayerDefinitions => _layerDefs;

    /// <summary>
    /// Updates a full line layer from a decoded byte array (up to 24 bytes).
    /// Called when a data-type dataref is received as a decoded string.
    /// </summary>
    /// <param name="dataRefBase">The dataref base name.</param>
    /// <param name="bytes">Decoded byte values — one per character position.</param>
    public void UpdateLine(string dataRefBase, byte[] bytes)
    {
        if (!_layers.TryGetValue(dataRefBase, out var buffer))
        {
            buffer = new int[McduConstants.CharsPerLine];
            _layers[dataRefBase] = buffer;
        }

        int len = Math.Min(bytes.Length, McduConstants.CharsPerLine);
        for (int i = 0; i < len; i++)
            buffer[i] = bytes[i];
        for (int i = len; i < McduConstants.CharsPerLine; i++)
            buffer[i] = 0;
    }

    /// <summary>
    /// Composes all layers into the page and returns it.
    /// The page uses dirty-tracking — only call <see cref="McduPage.Encode"/> if
    /// <see cref="McduPage.IsDirty"/> is true.
    /// </summary>
    public McduPage Compose()
    {
        // Clear page to spaces
        for (int line = 0; line < McduConstants.PageLines; line++)
            for (int col = 0; col < McduConstants.CharsPerLine; col++)
                _page.SetCell(line, col, ' ', McduColor.White, false);

        // Overlay each layer — last non-empty character wins
        foreach (var def in _layerDefs)
        {
            if (!_layers.TryGetValue(def.DataRefBase, out var buffer))
                continue;

            McduColor color = McduConstants.ColorFromChar(def.ColorChar);

            for (int col = 0; col < McduConstants.CharsPerLine; col++)
            {
                int val = buffer[col];
                if (val == 0 || val == 0x20) continue; // empty/space = transparent

                char ch;
                McduColor cellColor;

                if (def.ColorChar == 's')
                    (ch, cellColor) = DecodeSymbol(val);
                else
                {
                    ch = (char)val;
                    cellColor = color;
                }

                _page.SetCell(def.DisplayLine, col, ch, cellColor, def.SmallFont);
            }
        }

        // Scratchpad (line 13) — combine spw (white) and spa (amber)
        ComposeScratchpad();

        return _page;
    }

    /// <summary>Sets the VertSlewKeys value (affects arrow display on scratchpad).</summary>
    public void SetVertSlewKeys(int value) => _page.VertSlewKeys = value;

    // ========================================================================
    // Scratchpad composition — spw and spa layers merge into line 13
    // ========================================================================

    private void ComposeScratchpad()
    {
        _layers.TryGetValue("AirbusFBW/MCDU1spw", out var spw);
        _layers.TryGetValue("AirbusFBW/MCDU1spa", out var spa);

        if (spw == null && spa == null) return;

        // Trim trailing zeros (workaround for buggy spa/spw data from ToLiss)
        TrimTrailingZeros(spw);
        TrimTrailingZeros(spa);

        for (int col = 0; col < McduConstants.CharsPerLine; col++)
        {
            int wVal = spw?[col] ?? 0;
            int aVal = spa?[col] ?? 0;

            if (wVal != 0 && aVal == 0)
                _page.SetCell(13, col, (char)wVal, McduColor.White, false);
            else if (wVal == 0 && aVal != 0)
                _page.SetCell(13, col, (char)aVal, McduColor.Amber, false);
            // else: both zero ? stays as space (already cleared)
        }
    }

    private static void TrimTrailingZeros(int[]? buffer)
    {
        if (buffer == null) return;
        for (int i = 0; i < buffer.Length; i++)
        {
            if (buffer[i] == 0)
            {
                Array.Clear(buffer, i, buffer.Length - i);
                break;
            }
        }
    }

    /// <summary>
    /// Decodes ToLiss 's' (symbol) layer values into display glyphs
    /// with per-symbol colors matching the real Airbus MCDU.
    /// </summary>
    private static (char Char, McduColor Color) DecodeSymbol(int val) => (char)val switch
    {
        'A' => ('[', McduColor.Cyan),     // blue brackets
        'B' => (']', McduColor.Cyan),     // blue brackets
        '0' => ('<', McduColor.Cyan),     // small blue arrow left
        '1' => ('>', McduColor.Cyan),     // small blue arrow right
        '2' => ('<', McduColor.White),    // small white arrow left (title)
        '3' => ('>', McduColor.White),    // small white arrow right (title)
        '4' => ('<', McduColor.Amber),    // small amber arrow left (content)
        '5' => ('>', McduColor.Amber),    // small amber arrow right (content)
        'E' => ('#', McduColor.Amber),    // amber box
        _ => ((char)val, McduColor.Magenta) // fallback: magenta
    };

    // ========================================================================
    // Layer definition builder — enumerates all ToLiss MCDU display datarefs
    // ========================================================================

    private static LayerDef[] BuildLayerDefs()
    {
        var defs = new List<LayerDef>();

        // Title (line 0)
        defs.Add(new("AirbusFBW/MCDU1titleg", 0, 'G', false));
        defs.Add(new("AirbusFBW/MCDU1titles", 0, 's', false));
        defs.Add(new("AirbusFBW/MCDU1titlew", 0, 'W', false));
        defs.Add(new("AirbusFBW/MCDU1titley", 0, 'Y', false));
        defs.Add(new("AirbusFBW/MCDU1titleb", 0, 'B', false));
        defs.Add(new("AirbusFBW/MCDU1stitley", 0, 'Y', true));
        defs.Add(new("AirbusFBW/MCDU1stitlew", 0, 'W', true));
        defs.Add(new("AirbusFBW/MCDU1stitleg", 0, 'G', true));
        defs.Add(new("AirbusFBW/MCDU1stitleb", 0, 'B', true));

        // Labels (lines 1,3,5,7,9,11) — small font unless 'L' variant
        string[] labelSmallColors = ["w", "a", "g", "b", "y", "m", "s"];
        for (int n = 1; n <= 6; n++)
        {
            int displayLine = n * 2 - 1;
            foreach (var c in labelSmallColors)
                defs.Add(new($"AirbusFBW/MCDU1label{n}{c}", displayLine, c[0], true));
            // Large labels
            defs.Add(new($"AirbusFBW/MCDU1label{n}Lg", displayLine, 'G', false));
            defs.Add(new($"AirbusFBW/MCDU1label{n}Lw", displayLine, 'W', false));
        }

        // Content (lines 2,4,6,8,10,12) — large font
        string[] contLargeColors = ["b", "m", "a", "w", "g", "s", "y"];
        string[] contSmallColors = ["m", "a", "g", "b", "w", "y", "s"];
        for (int n = 1; n <= 6; n++)
        {
            int displayLine = n * 2;
            foreach (var c in contLargeColors)
                defs.Add(new($"AirbusFBW/MCDU1cont{n}{c}", displayLine, c[0], false));
            foreach (var c in contSmallColors)
                defs.Add(new($"AirbusFBW/MCDU1scont{n}{c}", displayLine, c[0], true));
        }

        // Scratchpad handled separately in ComposeScratchpad()
        // but we still need layer entries for UpdateCell routing
        defs.Add(new("AirbusFBW/MCDU1spw", 13, 'W', false));
        defs.Add(new("AirbusFBW/MCDU1spa", 13, 'A', false));

        return [.. defs];
    }
}
