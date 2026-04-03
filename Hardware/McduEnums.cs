// Copyright (c) 2026 Klemens Urban <klemens.urban@outlook.com>
// Hardware protocol definitions derived from reverse engineering by
// memo5@gmx.at (https://github.com/schenlap/winwing_mcdu)
// SPDX-License-Identifier: GPL-3.0-only

namespace nocscienceat.WinWingMcdu.Hardware;

/// <summary>Bitmask identifying which WinWing MCDU device variant is connected.</summary>
[Flags]
public enum McduDeviceMask
{
    None = 0,
    Mcdu = 0x01,
    Captain = 0x10,
    FirstOfficer = 0x20,
    Observer = 0x40
}

/// <summary>LED identifiers on the WinWing MCDU hardware.</summary>
public enum McduLed : byte
{
    Backlight = 0,
    ScreenBacklight = 1,
    Fail = 8,
    Fm = 9,
    Mcdu = 10,
    Menu = 11,
    Fm1 = 12,
    Ind = 13,
    Rdy = 14,
    Status = 15,
    Fm2 = 16
}

/// <summary>MCDU display color identifiers.</summary>
public enum McduColor : byte
{
    Black = 0,
    Amber = 1,
    White = 2,
    Cyan = 3,
    Green = 4,
    Magenta = 5,
    Red = 6,
    Yellow = 7,
    Grey = 8,
    Symbol = 9  // special 's' color from ToLiss
}
