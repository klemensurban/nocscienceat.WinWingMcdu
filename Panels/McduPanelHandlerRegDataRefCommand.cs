// Copyright (c) 2026 Klemens Urban <klemens.urban@outlook.com>
// SPDX-License-Identifier: GPL-3.0-only

using nocscienceat.WinWingMcdu.Hardware;

namespace nocscienceat.WinWingMcdu.Panels;

public partial class McduPanelHandler
{
    /// <summary>
    /// Button dispatch table: maps HID button ID ? (label, command key).
    /// Built in <see cref="CreateButtonDispatchTable"/> after device detection.
    /// </summary>
    private Dictionary<int, (string Label, string CommandKey)> _buttonMap = [];

    /// <summary>
    /// Registers all dataref paths and X-Plane command paths used by the MCDU panel.
    /// Uses the detected unit to switch between MCDU1 (Captain), MCDU2 (FO) and MCDU3 (Observer) paths.
    /// Called by the base class before <see cref="OnConnectedAsync"/>.
    /// </summary>
    protected override void RegisterDataRefsAndCommands()
    {
        // Unit-specific paths: MCDU1 (Captain) / MCDU2 (FO) / MCDU3 (Observer).
        string mcdu = UnitToken;

        // ===== Key commands =====
        RegisterCommands(
        [
            // Line Select Keys
            ("LSK1L",       $"AirbusFBW/{mcdu}LSK1L"),
            ("LSK2L",       $"AirbusFBW/{mcdu}LSK2L"),
            ("LSK3L",       $"AirbusFBW/{mcdu}LSK3L"),
            ("LSK4L",       $"AirbusFBW/{mcdu}LSK4L"),
            ("LSK5L",       $"AirbusFBW/{mcdu}LSK5L"),
            ("LSK6L",       $"AirbusFBW/{mcdu}LSK6L"),
            ("LSK1R",       $"AirbusFBW/{mcdu}LSK1R"),
            ("LSK2R",       $"AirbusFBW/{mcdu}LSK2R"),
            ("LSK3R",       $"AirbusFBW/{mcdu}LSK3R"),
            ("LSK4R",       $"AirbusFBW/{mcdu}LSK4R"),
            ("LSK5R",       $"AirbusFBW/{mcdu}LSK5R"),
            ("LSK6R",       $"AirbusFBW/{mcdu}LSK6R"),

            // Page keys
            ("DirTo",       $"AirbusFBW/{mcdu}DirTo"),
            ("Prog",        $"AirbusFBW/{mcdu}Prog"),
            ("Perf",        $"AirbusFBW/{mcdu}Perf"),
            ("Init",        $"AirbusFBW/{mcdu}Init"),
            ("Data",        $"AirbusFBW/{mcdu}Data"),
            ("Iscs",        "toliss_airbus/iscs_open"),
            ("KeyBright",   $"AirbusFBW/{mcdu}KeyBright"),
            ("Fpln",        $"AirbusFBW/{mcdu}Fpln"),
            ("RadNav",      $"AirbusFBW/{mcdu}RadNav"),
            ("FuelPred",    $"AirbusFBW/{mcdu}FuelPred"),
            ("SecFpln",     $"AirbusFBW/{mcdu}SecFpln"),
            ("ATC",         $"AirbusFBW/{mcdu}ATC"),
            ("Menu",        $"AirbusFBW/{mcdu}Menu"),
            ("KeyDim",      $"AirbusFBW/{mcdu}KeyDim"),
            ("Airport",     $"AirbusFBW/{mcdu}Airport"),


            // Navigation keys
            ("SlewLeft",    $"AirbusFBW/{mcdu}SlewLeft"),
            ("SlewUp",      $"AirbusFBW/{mcdu}SlewUp"),
            ("SlewRight",   $"AirbusFBW/{mcdu}SlewRight"),
            ("SlewDown",    $"AirbusFBW/{mcdu}SlewDown"),

            // Numeric keys
            ("Key1",        $"AirbusFBW/{mcdu}Key1"),
            ("Key2",        $"AirbusFBW/{mcdu}Key2"),
            ("Key3",        $"AirbusFBW/{mcdu}Key3"),
            ("Key4",        $"AirbusFBW/{mcdu}Key4"),
            ("Key5",        $"AirbusFBW/{mcdu}Key5"),
            ("Key6",        $"AirbusFBW/{mcdu}Key6"),
            ("Key7",        $"AirbusFBW/{mcdu}Key7"),
            ("Key8",        $"AirbusFBW/{mcdu}Key8"),
            ("Key9",        $"AirbusFBW/{mcdu}Key9"),
            ("KeyDecimal",  $"AirbusFBW/{mcdu}KeyDecimal"),
            ("Key0",        $"AirbusFBW/{mcdu}Key0"),
            ("KeyPM",       $"AirbusFBW/{mcdu}KeyPM"),

            // Alpha keys A-Z
            ("KeyA",        $"AirbusFBW/{mcdu}KeyA"),
            ("KeyB",        $"AirbusFBW/{mcdu}KeyB"),
            ("KeyC",        $"AirbusFBW/{mcdu}KeyC"),
            ("KeyD",        $"AirbusFBW/{mcdu}KeyD"),
            ("KeyE",        $"AirbusFBW/{mcdu}KeyE"),
            ("KeyF",        $"AirbusFBW/{mcdu}KeyF"),
            ("KeyG",        $"AirbusFBW/{mcdu}KeyG"),
            ("KeyH",        $"AirbusFBW/{mcdu}KeyH"),
            ("KeyI",        $"AirbusFBW/{mcdu}KeyI"),
            ("KeyJ",        $"AirbusFBW/{mcdu}KeyJ"),
            ("KeyK",        $"AirbusFBW/{mcdu}KeyK"),
            ("KeyL",        $"AirbusFBW/{mcdu}KeyL"),
            ("KeyM",        $"AirbusFBW/{mcdu}KeyM"),
            ("KeyN",        $"AirbusFBW/{mcdu}KeyN"),
            ("KeyO",        $"AirbusFBW/{mcdu}KeyO"),
            ("KeyP",        $"AirbusFBW/{mcdu}KeyP"),
            ("KeyQ",        $"AirbusFBW/{mcdu}KeyQ"),
            ("KeyR",        $"AirbusFBW/{mcdu}KeyR"),
            ("KeyS",        $"AirbusFBW/{mcdu}KeyS"),
            ("KeyT",        $"AirbusFBW/{mcdu}KeyT"),
            ("KeyU",        $"AirbusFBW/{mcdu}KeyU"),
            ("KeyV",        $"AirbusFBW/{mcdu}KeyV"),
            ("KeyW",        $"AirbusFBW/{mcdu}KeyW"),
            ("KeyX",        $"AirbusFBW/{mcdu}KeyX"),
            ("KeyY",        $"AirbusFBW/{mcdu}KeyY"),
            ("KeyZ",        $"AirbusFBW/{mcdu}KeyZ"),

            // Special keys
            ("KeySlash",    $"AirbusFBW/{mcdu}KeySlash"),
            ("KeySpace",    $"AirbusFBW/{mcdu}KeySpace"),
            ("KeyOverfly",  $"AirbusFBW/{mcdu}KeyOverfly"),
            ("KeyClear",    $"AirbusFBW/{mcdu}KeyClear"),
        ]);

        // ===== Datarefs (brightness, annunciators, vert slew) =====
        RegisterDataRefs(
        [
            ("ScreenBrightness",  "AirbusFBW/DUBrightness"),
            ("KeyBacklight",      "ckpt/fped/lights/mainPedLeft/anim"),
            ("VertSlewKeys",      $"AirbusFBW/{mcdu}VertSlewKeys"),
        ]);

        // Display datarefs are subscribed programmatically via McduDisplayComposer.LayerDefinitions
    }

    /// <summary>
    /// Builds the HID button ID ? command key dispatch table.
    /// </summary>
    private void CreateButtonDispatchTable()
    {
        _buttonMap = new Dictionary<int, (string Label, string CommandKey)>
        {
            // LSK
            [0]  = ("LSK1L",       "LSK1L"),
            [1]  = ("LSK2L",       "LSK2L"),
            [2]  = ("LSK3L",       "LSK3L"),
            [3]  = ("LSK4L",       "LSK4L"),
            [4]  = ("LSK5L",       "LSK5L"),
            [5]  = ("LSK6L",       "LSK6L"),
            [6]  = ("LSK1R",       "LSK1R"),
            [7]  = ("LSK2R",       "LSK2R"),
            [8]  = ("LSK3R",       "LSK3R"),
            [9]  = ("LSK4R",       "LSK4R"),
            [10] = ("LSK5R",       "LSK5R"),
            [11] = ("LSK6R",       "LSK6R"),

            // Page keys
            [12] = ("DIR TO",      "DirTo"),
            [13] = ("PROG",        "Prog"),
            [14] = ("PERF",        "Perf"),
            [15] = ("INIT",        "Init"),
            [16] = ("DATA",        "Data"),
            // [17] = ("unused",        ""),
            [18] = ("BRT",         "KeyBright"),
            [19] = ("FPLN",        "Fpln"),
            [20] = ("RAD NAV",     "RadNav"),
            [21] = ("FUEL",        "FuelPred"),
            [22] = ("SEC FPLN",    "SecFpln"),
            [23] = ("ATC",         "ATC"),
            [24] = ("MENU",        "Menu"),
            [25] = ("DIM",         "KeyDim"),
            [26] = ("AIRPORT",     "Airport"),
            [27] = ("ISCS",        "Iscs"),

            // Navigation
            [28] = ("SLEW LEFT",   "SlewLeft"),
            [29] = ("SLEW UP",     "SlewUp"),
            [30] = ("SLEW RIGHT",  "SlewRight"),
            [31] = ("SLEW DOWN",   "SlewDown"),

            // Numeric
            [32] = ("1",           "Key1"),
            [33] = ("2",           "Key2"),
            [34] = ("3",           "Key3"),
            [35] = ("4",           "Key4"),
            [36] = ("5",           "Key5"),
            [37] = ("6",           "Key6"),
            [38] = ("7",           "Key7"),
            [39] = ("8",           "Key8"),
            [40] = ("9",           "Key9"),
            [41] = ("DOT",         "KeyDecimal"),
            [42] = ("0",           "Key0"),
            [43] = ("+/-",         "KeyPM"),

            // Alpha A-Z (IDs 44-69)
            [44] = ("A", "KeyA"), [45] = ("B", "KeyB"), [46] = ("C", "KeyC"),
            [47] = ("D", "KeyD"), [48] = ("E", "KeyE"), [49] = ("F", "KeyF"),
            [50] = ("G", "KeyG"), [51] = ("H", "KeyH"), [52] = ("I", "KeyI"),
            [53] = ("J", "KeyJ"), [54] = ("K", "KeyK"), [55] = ("L", "KeyL"),
            [56] = ("M", "KeyM"), [57] = ("N", "KeyN"), [58] = ("O", "KeyO"),
            [59] = ("P", "KeyP"), [60] = ("Q", "KeyQ"), [61] = ("R", "KeyR"),
            [62] = ("S", "KeyS"), [63] = ("T", "KeyT"), [64] = ("U", "KeyU"),
            [65] = ("V", "KeyV"), [66] = ("W", "KeyW"), [67] = ("X", "KeyX"),
            [68] = ("Y", "KeyY"), [69] = ("Z", "KeyZ"),

            // Special
            [70] = ("/",           "KeySlash"),
            [71] = ("SPACE",       "KeySpace"),
            [72] = ("OVFY",        "KeyOverfly"),
            [73] = ("CLR",         "KeyClear"),
        };
    }
}
