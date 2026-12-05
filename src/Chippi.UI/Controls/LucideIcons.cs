// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Collections.Frozen;
using System.Reflection;
using System.Windows.Media;

namespace Chippi.UI.Controls;

/// <summary>
/// Lucide-style stroke icons (Lucide is ISC-licensed) as frozen geometries on a 24x24 grid.
/// XAML uses them through <c>{x:Static c:LucideIcons.Name}</c>; module descriptors name them by
/// key, resolved with <see cref="Get"/>. Ported from Hopper and extended for Chippi.
/// </summary>
public static class LucideIcons
{
    // Lucide package.svg (ISC): the shared Apps menu.
    public static Geometry Package { get; } = G("M11,21.73 a2,2 0 0 0 2,0 l7,-4 A2,2 0 0 0 21,16 V8 a2,2 0 0 0 -1,-1.73 l-7,-4 a2,2 0 0 0 -2,0 l-7,4 A2,2 0 0 0 3,8 v8 a2,2 0 0 0 1,1.73 Z M12,22 V12 M3.29,7 L12,12 L20.71,7 M7.5,4.27 l9,5.15");
    private static Geometry G(string data)
    {
        var g = Geometry.Parse(data);
        g.Freeze();
        return g;
    }

    public static Geometry ArrowDown { get; } = G("M12,5 V19 M5,12 L12,19 L19,12");
    public static Geometry ArrowUp { get; } = G("M12,19 V5 M5,12 L12,5 L19,12");

    public static Geometry Mouse { get; } = G("M12,2 a7,7 0 0 1 7,7 v6 a7,7 0 0 1 -14,0 V9 a7,7 0 0 1 7,-7 Z M12,6 v4");
    public static Geometry Pointer { get; } = G("M4.037,4.688 a.495,.495 0 0 1 .651,-.651 l16,6.5 a.5,.5 0 0 1 -.063,.947 l-6.124,1.58 a2,2 0 0 0 -1.438,1.435 l-1.579,6.126 a.5,.5 0 0 1 -.947,.063 Z");
    public static Geometry UnfoldVertical { get; } = G("M12,22 v-6 M12,8 V2 M4,12 H2 M10,12 H8 M16,12 h-2 M22,12 h-2 M15,19 l-3,3 l-3,-3 M15,5 l-3,-3 l-3,3");
    public static Geometry ChevronsDown { get; } = G("M7,6 l5,5 l5,-5 M7,13 l5,5 l5,-5");
    public static Geometry SquareStop { get; } = G("M7.5,6 h9 a1.5,1.5 0 0 1 1.5,1.5 v9 a1.5,1.5 0 0 1 -1.5,1.5 h-9 a1.5,1.5 0 0 1 -1.5,-1.5 v-9 a1.5,1.5 0 0 1 1.5,-1.5 Z");
    public static Geometry Scroll { get; } = G("M7,15 l5,5 l5,-5 M7,9 l5,-5 l5,5");
    public static Geometry MoveVertical { get; } = G("M12,2 v20 M8,18 l4,4 l4,-4 M8,6 l4,-4 l4,4");
    public static Geometry ShieldX { get; } = G("M20,13 c0,5 -3.5,7.5 -7.66,8.95 a1,1 0 0 1 -.67,-.01 C7.5,20.5 4,18 4,13 V6 a1,1 0 0 1 1,-1 c2,0 4.5,-1.2 6.24,-2.72 a1.17,1.17 0 0 1 1.52,0 C14.51,3.81 17,5 19,5 a1,1 0 0 1 1,1 Z M14.5,9.5 l-5,5 M9.5,9.5 l5,5");

    // Devices (from Hopper).
    public static Geometry Monitor { get; } = G("M4,3 H20 A2,2 0 0 1 22,5 V15 A2,2 0 0 1 20,17 H4 A2,2 0 0 1 2,15 V5 A2,2 0 0 1 4,3 Z M8,21 H16 M12,17 V21");
    public static Geometry AudioLines { get; } = G("M2,10 v4 M6,6 v12 M10,3 v18 M14,8 v8 M18,5 v14 M22,10 v4");
    public static Geometry Headphones { get; } = G("M3,14 h3 a2,2 0 0 1 2,2 v3 a2,2 0 0 1 -2,2 H5 a2,2 0 0 1 -2,-2 v-5 a9,9 0 0 1 18,0 v5 a2,2 0 0 1 -2,2 h-1 a2,2 0 0 1 -2,-2 v-3 a2,2 0 0 1 2,-2 h3");
    public static Geometry Earbuds { get; } = G("M5,8 a3,3 0 1 0 6,0 a3,3 0 1 0 -6,0 Z M8,11 v5 a1.5,1.5 0 0 0 1.5,1.5 M13,8 a3,3 0 1 0 6,0 a3,3 0 1 0 -6,0 Z M16,11 v5 a1.5,1.5 0 0 1 -1.5,1.5");
    public static Geometry AudioWaveform { get; } = G("M2,13 a2,2 0 0 0 2,-2 V7 a2,2 0 0 1 4,0 v13 a2,2 0 0 0 4,0 V4 a2,2 0 0 1 4,0 v13 a2,2 0 0 0 4,0 v-4 a2,2 0 0 1 2,-2");
    public static Geometry Mic { get; } = G("M12,2 a3,3 0 0 0 -3,3 v7 a3,3 0 0 0 6,0 V5 a3,3 0 0 0 -3,-3 Z M19,10 v2 a7,7 0 0 1 -14,0 v-2 M12,19 v3 M8,22 h8");
    public static Geometry MicOff { get; } = G("M2,2 L22,22 M18.89,13.23 A7.12,7.12 0 0 0 19,12 V10 M5,10 V12 A7,7 0 0 0 17,17 M15,9.34 V5 A3,3 0 0 0 9.32,3.67 M9,9 V12 A3,3 0 0 0 14.12,14.12 M12,19 V22");
    public static Geometry Video { get; } = G("M22,8 L16,12 L22,16 Z M4,6 H14 A2,2 0 0 1 16,8 V16 A2,2 0 0 1 14,18 H4 A2,2 0 0 1 2,16 V8 A2,2 0 0 1 4,6 Z");
    public static Geometry Music { get; } = G("M9,18 V5 L21,3 V16 M3,18 a3,3 0 1 0 6,0 a3,3 0 1 0 -6,0 Z M15,16 a3,3 0 1 0 6,0 a3,3 0 1 0 -6,0 Z");
    public static Geometry Speaker { get; } = G("M11,5 L6,9 L2,9 L2,15 L6,15 L11,19 Z M15.5,8.5 a5,5 0 0 1 0,7 M19,5 a10,10 0 0 1 0,14");

    // Shell and controls (from Hopper).
    public static Geometry Sliders { get; } = G("M21,4 H14 M10,4 H3 M21,12 H12 M8,12 H3 M21,20 H16 M12,20 H3 M14,2 V6 M8,10 V14 M16,18 V22");
    public static Geometry Settings { get; } = G("M12.22,2 h-.44 a2,2 0 0 0 -2,2 v.18 a2,2 0 0 1 -1,1.73 l-.43.25 a2,2 0 0 1 -2,0 l-.15-.08 a2,2 0 0 0 -2.73.73 l-.22.38 a2,2 0 0 0 .73,2.73 l.15.1 a2,2 0 0 1 1,1.72 v.51 a2,2 0 0 1 -1,1.74 l-.15.09 a2,2 0 0 0 -.73,2.73 l.22.38 a2,2 0 0 0 2.73.73 l.15-.08 a2,2 0 0 1 2,0 l.43.25 a2,2 0 0 1 1,1.73 V20 a2,2 0 0 0 2,2 h.44 a2,2 0 0 0 2,-2 v-.18 a2,2 0 0 1 1,-1.73 l.43-.25 a2,2 0 0 1 2,0 l.15.08 a2,2 0 0 0 2.73-.73 l.22-.39 a2,2 0 0 0 -.73,-2.73 l-.15-.08 a2,2 0 0 1 -1,-1.74 v-.5 a2,2 0 0 1 1,-1.74 l.15-.09 a2,2 0 0 0 .73,-2.73 l-.22-.38 a2,2 0 0 0 -2.73,-.73 l-.15.08 a2,2 0 0 1 -2,0 l-.43-.25 a2,2 0 0 1 -1,-1.73 V4 a2,2 0 0 0 -2,-2 Z M12,9 a3,3 0 1 0 0,6 a3,3 0 1 0 0,-6 Z");
    public static Geometry ChevronLeft { get; } = G("M15,18 L9,12 L15,6");
    public static Geometry ChevronRight { get; } = G("M9,18 L15,12 L9,6");
    public static Geometry ChevronDown { get; } = G("M6,9 L12,15 L18,9");
    public static Geometry Up { get; } = G("M18,15 L12,9 L6,15");
    public static Geometry Down { get; } = G("M6,9 L12,15 L18,9");
    public static Geometry Trash { get; } = G("M3,6 H21 M19,6 V20 a2,2 0 0 1 -2,2 H7 a2,2 0 0 1 -2,-2 V6 M8,6 V4 a2,2 0 0 1 2,-2 h4 a2,2 0 0 1 2,2 v2");
    public static Geometry Plus { get; } = G("M12,5 V19 M5,12 H19");
    public static Geometry ExternalLink { get; } = G("M15,3 h6 v6 M10,14 L21,3 M18,13 v6 a2,2 0 0 1 -2,2 H5 a2,2 0 0 1 -2,-2 V8 a2,2 0 0 1 2,-2 h6");
    public static Geometry Power { get; } = G("M12,2 v10 M18.4,6.6 a9,9 0 1 1 -12.77,0.04");
    public static Geometry Moon { get; } = G("M12,3 a6,6 0 0 0 9,9 a9,9 0 1 1 -9,-9 Z");
    public static Geometry Sun { get; } = G("M16,12 a4,4 0 1 0 -8,0 a4,4 0 1 0 8,0 Z M12,2 v2 M12,20 v2 M4.93,4.93 l1.41,1.41 M17.66,17.66 l1.41,1.41 M2,12 h2 M20,12 h2 M6.34,17.66 l-1.41,1.41 M19.07,4.93 l-1.41,1.41");
    public static Geometry Minus { get; } = G("M5,12 H19");
    public static Geometry Square { get; } = G("M6,4 H18 a2,2 0 0 1 2,2 V18 a2,2 0 0 1 -2,2 H6 a2,2 0 0 1 -2,-2 V6 a2,2 0 0 1 2,-2 Z");
    public static Geometry Expand { get; } = G("M7,9 L12,4 L17,9 M7,15 L12,20 L17,15");
    public static Geometry Close { get; } = G("M18,6 L6,18 M6,6 L18,18");
    public static Geometry Info { get; } = G("M12,2 a10,10 0 1 0 0,20 a10,10 0 1 0 0,-20 Z M12,16 V12 M12,8 h0.01");

    // Added for Chippi.
    public static Geometry Search { get; } = G("M11,3 a8,8 0 1 0 0,16 a8,8 0 1 0 0,-16 Z M21,21 L16.65,16.65");
    public static Geometry Menu { get; } = G("M4,6 H20 M4,12 H20 M4,18 H20");
    public static Geometry Check { get; } = G("M20,6 L9,17 L4,12");
    public static Geometry Volume { get; } = G("M11,5 L6,9 H2 V15 H6 L11,19 Z M15.54,8.46 a5,5 0 0 1 0,7.07 M19.07,4.93 a10,10 0 0 1 0,14.14");
    public static Geometry VolumeMuted { get; } = G("M11,5 L6,9 H2 V15 H6 L11,19 Z M22,9 L16,15 M16,9 L22,15");
    public static Geometry Undo { get; } = G("M9,14 L4,9 L9,4 M4,9 H14.5 a5.5,5.5 0 0 1 5.5,5.5 a5.5,5.5 0 0 1 -5.5,5.5 H11");
    public static Geometry Coffee { get; } = G("M10,2 v2 M14,2 v2 M6,2 v2 M16,8 a1,1 0 0 1 1,1 v8 a4,4 0 0 1 -4,4 H7 a4,4 0 0 1 -4,-4 V9 a1,1 0 0 1 1,-1 h14 a4,4 0 1 1 0,8 h-1");
    public static Geometry Zap { get; } = G("M13,2 L3,14 H12 L11,22 L21,10 H12 Z");
    public static Geometry Cpu { get; } = G("M6,4 H18 a2,2 0 0 1 2,2 V18 a2,2 0 0 1 -2,2 H6 a2,2 0 0 1 -2,-2 V6 a2,2 0 0 1 2,-2 Z M9,9 H15 V15 H9 Z M15,2 v2 M15,20 v2 M2,15 h2 M2,9 h2 M20,15 h2 M20,9 h2 M9,2 v2 M9,20 v2");
    public static Geometry Activity { get; } = G("M22,12 H18 L15,21 L9,3 L6,12 H2");
    public static Geometry Folder { get; } = G("M20,20 a2,2 0 0 0 2,-2 V8 a2,2 0 0 0 -2,-2 H12.1 a2,2 0 0 1 -1.69,-0.9 L9.6,3.9 A2,2 0 0 0 7.93,3 H4 a2,2 0 0 0 -2,2 V18 a2,2 0 0 0 2,2 Z");
    public static Geometry Download { get; } = G("M21,15 v4 a2,2 0 0 1 -2,2 H5 a2,2 0 0 1 -2,-2 v-4 M7,10 L12,15 L17,10 M12,15 V3");
    public static Geometry Clipboard { get; } = G("M9,2 H15 a1,1 0 0 1 1,1 V5 a1,1 0 0 1 -1,1 H9 a1,1 0 0 1 -1,-1 V3 a1,1 0 0 1 1,-1 Z M16,4 h2 a2,2 0 0 1 2,2 v14 a2,2 0 0 1 -2,2 H6 a2,2 0 0 1 -2,-2 V6 a2,2 0 0 1 2,-2 h2");
    public static Geometry ClipboardList { get; } = G("M9,2 H15 a1,1 0 0 1 1,1 V5 a1,1 0 0 1 -1,1 H9 a1,1 0 0 1 -1,-1 V3 a1,1 0 0 1 1,-1 Z M16,4 h2 a2,2 0 0 1 2,2 v14 a2,2 0 0 1 -2,2 H6 a2,2 0 0 1 -2,-2 V6 a2,2 0 0 1 2,-2 h2 M12,11 h4 M12,16 h4 M8,11 h.01 M8,16 h.01");
    public static Geometry ClipboardType { get; } = G("M9,2 H15 a1,1 0 0 1 1,1 V5 a1,1 0 0 1 -1,1 H9 a1,1 0 0 1 -1,-1 V3 a1,1 0 0 1 1,-1 Z M16,4 h2 a2,2 0 0 1 2,2 v14 a2,2 0 0 1 -2,2 H6 a2,2 0 0 1 -2,-2 V6 a2,2 0 0 1 2,-2 h2 M9,12 v-1 h6 v1 M11,17 h2 M12,11 v6");
    public static Geometry Link { get; } = G("M10,13 a5,5 0 0 0 7.54,0.54 l3,-3 a5,5 0 0 0 -7.07,-7.07 l-1.72,1.71 M14,11 a5,5 0 0 0 -7.54,-0.54 l-3,3 a5,5 0 0 0 7.07,7.07 l1.71,-1.71");
    public static Geometry NotebookPen { get; } = G("M13.4,2 H6 a2,2 0 0 0 -2,2 v16 a2,2 0 0 0 2,2 h12 a2,2 0 0 0 2,-2 v-7.4 M2,6 h4 M2,10 h4 M2,14 h4 M2,18 h4 M21.378,5.626 a1,1 0 1 0 -3.004,-3.004 l-5.01,5.012 a2,2 0 0 0 -0.506,0.854 l-0.837,2.87 a0.5,0.5 0 0 0 0.62,0.62 l2.87,-0.837 a2,2 0 0 0 0.854,-0.506 Z");
    public static Geometry Inbox { get; } = G("M22,12 H16 L14,15 H10 L8,12 H2 M5.45,5.11 L2,12 v6 a2,2 0 0 0 2,2 h16 a2,2 0 0 0 2,-2 v-6 l-3.45,-6.89 A2,2 0 0 0 16.76,4 H7.24 a2,2 0 0 0 -1.79,1.11 Z");
    public static Geometry Camera { get; } = G("M14.5,4 h-5 L7,7 H4 a2,2 0 0 0 -2,2 v9 a2,2 0 0 0 2,2 h16 a2,2 0 0 0 2,-2 V9 a2,2 0 0 0 -2,-2 h-3 Z M12,10 a3,3 0 1 0 0,6 a3,3 0 1 0 0,-6 Z");
    public static Geometry AppWindow { get; } = G("M4,4 H20 a2,2 0 0 1 2,2 V18 a2,2 0 0 1 -2,2 H4 a2,2 0 0 1 -2,-2 V6 a2,2 0 0 1 2,-2 Z M2,8 H22 M6,4 V8 M10,4 V8");
    public static Geometry Ellipsis { get; } = G("M5,11 a1,1 0 1 0 0,2 a1,1 0 1 0 0,-2 Z M12,11 a1,1 0 1 0 0,2 a1,1 0 1 0 0,-2 Z M19,11 a1,1 0 1 0 0,2 a1,1 0 1 0 0,-2 Z");
    public static Geometry LayoutGrid { get; } = G("M4,3 H9 a1,1 0 0 1 1,1 V9 a1,1 0 0 1 -1,1 H4 a1,1 0 0 1 -1,-1 V4 a1,1 0 0 1 1,-1 Z M15,3 H20 a1,1 0 0 1 1,1 V9 a1,1 0 0 1 -1,1 H15 a1,1 0 0 1 -1,-1 V4 a1,1 0 0 1 1,-1 Z M15,14 H20 a1,1 0 0 1 1,1 V20 a1,1 0 0 1 -1,1 H15 a1,1 0 0 1 -1,-1 V15 a1,1 0 0 1 1,-1 Z M4,14 H9 a1,1 0 0 1 1,1 V20 a1,1 0 0 1 -1,1 H4 a1,1 0 0 1 -1,-1 V15 a1,1 0 0 1 1,-1 Z");

    /// <summary>Lucide layout-panel-left: Settings › Snap and its Shift+drag zones row (wave 3).</summary>
    public static Geometry LayoutPanelLeft { get; } = G("M4,3 H9 a1,1 0 0 1 1,1 V20 a1,1 0 0 1 -1,1 H4 a1,1 0 0 1 -1,-1 V4 a1,1 0 0 1 1,-1 Z M15,3 H20 a1,1 0 0 1 1,1 V9 a1,1 0 0 1 -1,1 H15 a1,1 0 0 1 -1,-1 V4 a1,1 0 0 1 1,-1 Z M15,14 H20 a1,1 0 0 1 1,1 V20 a1,1 0 0 1 -1,1 H15 a1,1 0 0 1 -1,-1 V15 a1,1 0 0 1 1,-1 Z");

    /// <summary>Lucide columns-2: the zone editor's Side by side.</summary>
    public static Geometry Columns { get; } = G("M5,3 H19 a2,2 0 0 1 2,2 V19 a2,2 0 0 1 -2,2 H5 a2,2 0 0 1 -2,-2 V5 a2,2 0 0 1 2,-2 Z M12,3 V21");

    /// <summary>Lucide rows-2: the zone editor's Stacked.</summary>
    public static Geometry Rows { get; } = G("M5,3 H19 a2,2 0 0 1 2,2 V19 a2,2 0 0 1 -2,2 H5 a2,2 0 0 1 -2,-2 V5 a2,2 0 0 1 2,-2 Z M3,12 H21");
    public static Geometry Wrench { get; } = G("M14.7,6.3 a1,1 0 0 0 0,1.4 l1.6,1.6 a1,1 0 0 0 1.4,0 l3.77,-3.77 a6,6 0 0 1 -7.94,7.94 l-6.91,6.91 a2.12,2.12 0 0 1 -3,-3 l6.91,-6.91 a6,6 0 0 1 7.94,-7.94 Z");
    public static Geometry Bell { get; } = G("M6,8 a6,6 0 0 1 12,0 c0,7 3,9 3,9 H3 s3,-2 3,-9 M10.3,21 a1.94,1.94 0 0 0 3.4,0");

    /// <summary>A screen with a small pill at the top: the island as a notification place (drawn for Chippi, not a Lucide original).</summary>
    public static Geometry IslandScreen { get; } = G("M4,4 H20 A2,2 0 0 1 22,6 V18 A2,2 0 0 1 20,20 H4 A2,2 0 0 1 2,18 V6 A2,2 0 0 1 4,4 Z M9.5,8 H14.5");

    public static Geometry TriangleAlert { get; } = G("M21.73,18 L13.73,4 a2,2 0 0 0 -3.48,0 L2.27,18 A2,2 0 0 0 4,21 H20 a2,2 0 0 0 1.73,-3 Z M12,9 V13 M12,17 h0.01");
    public static Geometry File { get; } = G("M15,2 H6 a2,2 0 0 0 -2,2 V20 a2,2 0 0 0 2,2 H18 a2,2 0 0 0 2,-2 V7 Z M14,2 V6 a2,2 0 0 0 2,2 H20");
    // Clipboard history's item kinds and row actions (Phase 5 design notes #2, #9).
    public static Geometry AlignLeft { get; } = G("M21,6 H3 M15,12 H3 M17,18 H3");
    public static Geometry Globe { get; } = G("M12,2 a10,10 0 1 0 0,20 a10,10 0 1 0 0,-20 Z M12,2 a14.5,14.5 0 0 0 0,20 a14.5,14.5 0 0 0 0,-20 M2,12 H22");
    public static Geometry Image { get; } = G("M5,3 H19 a2,2 0 0 1 2,2 V19 a2,2 0 0 1 -2,2 H5 a2,2 0 0 1 -2,-2 V5 a2,2 0 0 1 2,-2 Z M7,9 a2,2 0 1 0 4,0 a2,2 0 1 0 -4,0 M21,15 l-3.09,-3.09 a2,2 0 0 0 -2.83,0 L6,21");
    public static Geometry Files { get; } = G("M20,7 h-3 a2,2 0 0 1 -2,-2 V2 M9,18 a2,2 0 0 1 -2,-2 V4 a2,2 0 0 1 2,-2 h7 l4,4 v10 a2,2 0 0 1 -2,2 Z M3,7.6 v12.8 A1.6,1.6 0 0 0 4.6,22 h9.8");
    public static Geometry FileX { get; } = G("M15,2 H6 a2,2 0 0 0 -2,2 V20 a2,2 0 0 0 2,2 H18 a2,2 0 0 0 2,-2 V7 Z M14,2 V6 a2,2 0 0 0 2,2 H20 M14.5,12.5 l-5,5 M9.5,12.5 l5,5");
    public static Geometry Cloud { get; } = G("M17.5,19 H9 a7,7 0 1 1 6.71,-9 h1.79 a4.5,4.5 0 1 1 0,9 Z");
    public static Geometry Pin { get; } = G("M12,17 v5 M9,10.76 a2,2 0 0 1 -1.11,1.79 l-1.78,0.9 A2,2 0 0 0 5,15.24 V16 a1,1 0 0 0 1,1 h12 a1,1 0 0 0 1,-1 v-0.76 a2,2 0 0 0 -1.11,-1.79 l-1.78,-0.9 A2,2 0 0 1 15,10.76 V7 a1,1 0 0 1 1,-1 a2,2 0 0 0 0,-4 H8 a2,2 0 0 0 0,4 a1,1 0 0 1 1,1 Z");
    public static Geometry PinOff { get; } = G("M12,17 v5 M15,9.34 V7 a1,1 0 0 1 1,-1 a2,2 0 0 0 0,-4 H7.89 M2,2 L22,22 M9,9 v1.76 a2,2 0 0 1 -1.11,1.79 l-1.78,0.9 A2,2 0 0 0 5,15.24 V16 a1,1 0 0 0 1,1 h11");
    public static Geometry Clock { get; } = G("M12,2 a10,10 0 1 0 0,20 a10,10 0 1 0 0,-20 Z M12,6 V12 L16,14");
    public static Geometry Calculator { get; } = G("M6,2 H18 a2,2 0 0 1 2,2 V20 a2,2 0 0 1 -2,2 H6 a2,2 0 0 1 -2,-2 V4 a2,2 0 0 1 2,-2 Z M8,6 H16 M16,14 V18 M16,10 H16.01 M12,10 H12.01 M8,10 H8.01 M12,14 H12.01 M8,14 H8.01 M12,18 H12.01 M8,18 H8.01");
    public static Geometry Keyboard { get; } = G("M4,4 H20 a2,2 0 0 1 2,2 V18 a2,2 0 0 1 -2,2 H4 a2,2 0 0 1 -2,-2 V6 a2,2 0 0 1 2,-2 Z M6,8 h.01 M10,8 h.01 M14,8 h.01 M18,8 h.01 M8,12 h.01 M12,12 h.01 M16,12 h.01 M7,16 h10");
    public static Geometry Shield { get; } = G("M20,13 c0,5 -3.5,7.5 -7.66,8.95 a1,1 0 0 1 -.67,-.01 C7.5,20.5 4,18 4,13 V6 a1,1 0 0 1 1,-1 c2,0 4.5,-1.2 6.24,-2.72 a1.17,1.17 0 0 1 1.52,0 C14.51,3.81 17,5 19,5 a1,1 0 0 1 1,1 Z");
    public static Geometry Droplet { get; } = G("M12,22 a7,7 0 0 0 7,-7 c0,-2 -1,-3.9 -3,-5.5 s-3.5,-4 -4,-6.5 c-.5,2.5 -2,4.9 -4,6.5 C6,11.1 5,13 5,15 a7,7 0 0 0 7,7 Z");
    public static Geometry Eye { get; } = G("M2,12 s3,-7 10,-7 s10,7 10,7 s-3,7 -10,7 s-10,-7 -10,-7 Z M12,9 a3,3 0 1 0 0,6 a3,3 0 1 0 0,-6 Z");
    public static Geometry Play { get; } = G("M6,3 L20,12 L6,21 Z");
    public static Geometry Pause { get; } = G("M6,4 H10 V20 H6 Z M14,4 H18 V20 H14 Z");
    public static Geometry SkipBack { get; } = G("M19,20 L9,12 L19,4 Z M5,19 V5");
    public static Geometry SkipForward { get; } = G("M5,4 L15,12 L5,20 Z M19,5 V19");

    // Quick actions (Phase 5.5).
    public static Geometry Pencil { get; } = G("M21.174,6.812 a1,1 0 0 0 -3.986,-3.987 L3.842,16.174 a2,2 0 0 0 -.5,.83 l-1.321,4.352 a.5,.5 0 0 0 .623,.622 l4.353,-1.32 a2,2 0 0 0 .83,-.497 Z M15,5 l4,4");
    public static Geometry ToggleRight { get; } = G("M7,5 h10 a7,7 0 0 1 0,14 H7 A7,7 0 0 1 7,5 Z M14,12 a3,3 0 1 0 6,0 a3,3 0 1 0 -6,0");
    public static Geometry PanelBottom { get; } = G("M5,3 h14 a2,2 0 0 1 2,2 v14 a2,2 0 0 1 -2,2 H5 a2,2 0 0 1 -2,-2 V5 a2,2 0 0 1 2,-2 Z M3,15 h18");
    public static Geometry Screens { get; } = G("M8,3 h12 a2,2 0 0 1 2,2 v8 a2,2 0 0 1 -2,2 h-2 M4,7 h10 a2,2 0 0 1 2,2 v7 a2,2 0 0 1 -2,2 H4 a2,2 0 0 1 -2,-2 V9 a2,2 0 0 1 2,-2 Z M6,22 h6 M9,18 v4");
    public static Geometry Contrast { get; } = G("M22,12 a10,10 0 1 0 -20,0 a10,10 0 1 0 20,0 Z M12,18 a6,6 0 0 0 0,-12 v12 Z");
    public static Geometry Bluetooth { get; } = G("M7,7 L17,17 L12,22 V2 L17,7 L7,17");
    public static Geometry Wifi { get; } = G("M12,20 h0.01 M2,8.82 a15,15 0 0 1 20,0 M5,12.86 a10,10 0 0 1 14,0 M8.5,16.43 a5,5 0 0 1 7,0");
    public static Geometry CameraOff { get; } = G("M14.56,14.56 a3,3 0 1 1 -4.12,-4.12 M2,2 l20,20 M20,20 H4 a2,2 0 0 1 -2,-2 V9 a2,2 0 0 1 2,-2 h2 M9.7,4.02 A2,2 0 0 1 10,4 h4 a2,2 0 0 1 1.76,1.05 l0.49,0.9 A2,2 0 0 0 18,7 h2 a2,2 0 0 1 2,2 v7.34");
    public static Geometry Gauge { get; } = G("M12,14 l4,-4 M3.34,19 a10,10 0 1 1 17.32,0");
    public static Geometry Lock { get; } = G("M5,11 h14 a2,2 0 0 1 2,2 v7 a2,2 0 0 1 -2,2 H5 a2,2 0 0 1 -2,-2 v-7 a2,2 0 0 1 2,-2 Z M7,11 V7 a5,5 0 0 1 10,0 v4");
    public static Geometry MonitorOff { get; } = G("M17,17 H4 a2,2 0 0 1 -2,-2 V5 c0,-1.5 1,-2 1,-2 M22,15 V5 a2,2 0 0 0 -2,-2 H9 M8,21 h8 M12,17 v4 M2,2 l20,20");
    public static Geometry ScreenSaver { get; } = G("M4,3 h16 a2,2 0 0 1 2,2 v10 a2,2 0 0 1 -2,2 H4 a2,2 0 0 1 -2,-2 V5 a2,2 0 0 1 2,-2 Z M12,17 v4 M8,21 h8 M10,7.5 v5 l4,-2.5 Z");
    public static Geometry Eject { get; } = G("M5,19 h14 M12,5 l7,9 H5 Z");
    public static Geometry SquareX { get; } = G("M5,3 h14 a2,2 0 0 1 2,2 v14 a2,2 0 0 1 -2,2 H5 a2,2 0 0 1 -2,-2 V5 a2,2 0 0 1 2,-2 Z M9,9 l6,6 M15,9 l-6,6");
    public static Geometry Snowflake { get; } = G("M2,12 h20 M12,2 v20 M20,16 l-4,-4 l4,-4 M4,8 l4,4 l-4,4 M16,4 l-4,4 l-4,-4 M8,20 l4,-4 l4,4");
    public static Geometry RefreshCw { get; } = G("M3,12 a9,9 0 0 1 9,-9 a9.75,9.75 0 0 1 6.74,2.74 L21,8 M21,3 v5 h-5 M21,12 a9,9 0 0 1 -9,9 a9.75,9.75 0 0 1 -6.74,-2.74 L3,16 M8,16 H3 v5");
    public static Geometry HardDrive { get; } = G("M22,12 H2 M5.45,5.11 L2,12 v6 a2,2 0 0 0 2,2 h16 a2,2 0 0 0 2,-2 v-6 l-3.45,-6.89 A2,2 0 0 0 16.76,4 H7.24 a2,2 0 0 0 -1.79,1.11 Z M6,16 h0.01 M10,16 h0.01");
    public static Geometry LogOut { get; } = G("M9,21 H5 a2,2 0 0 1 -2,-2 V5 a2,2 0 0 1 2,-2 h4 M16,17 l5,-5 l-5,-5 M21,12 H9");

    // Command bar (Phase 5.5): a row's hide button, and a sum's or a conversion's answer.
    public static Geometry EyeOff { get; } = G("M10.73,5.08 A10.74,10.74 0 0 1 21.94,11.65 a1,1 0 0 1 0,0.7 a10.75,10.75 0 0 1 -1.44,2.49 M14.08,14.16 a3,3 0 0 1 -4.24,-4.24 M17.48,17.5 A10.75,10.75 0 0 1 2.06,12.35 a1,1 0 0 1 0,-0.7 A10.75,10.75 0 0 1 6.51,6.51 M2,2 L22,22");
    public static Geometry Equal { get; } = G("M5,9 H19 M5,15 H19");

    // Radial menu (Phase 5.5): the media, window and text slices, the submenus' Back, and a few to pick from.
    public static Geometry PlayPause { get; } = G("M3,5 l9,7 l-9,7 V5 Z M16,5 v14 M21,5 v14");
    public static Geometry VolumeUp { get; } = G("M11,5 L6,9 H2 V15 H6 L11,19 Z M15.54,8.46 a5,5 0 0 1 0,7.07 M19.07,4.93 a10,10 0 0 1 0,14.14");
    public static Geometry VolumeDown { get; } = G("M11,5 L6,9 H2 V15 H6 L11,19 Z M15.54,8.46 a5,5 0 0 1 0,7.07");
    public static Geometry SnapLeft { get; } = G("M4,4 h16 a1,1 0 0 1 1,1 v14 a1,1 0 0 1 -1,1 H4 a1,1 0 0 1 -1,-1 V5 a1,1 0 0 1 1,-1 Z M12,4 v16 M8.5,9.5 L6,12 l2.5,2.5");
    public static Geometry SnapRight { get; } = G("M4,4 h16 a1,1 0 0 1 1,1 v14 a1,1 0 0 1 -1,1 H4 a1,1 0 0 1 -1,-1 V5 a1,1 0 0 1 1,-1 Z M12,4 v16 M15.5,9.5 L18,12 l-2.5,2.5");
    public static Geometry Maximize { get; } = G("M8,3 H5 a2,2 0 0 0 -2,2 v3 M21,8 V5 a2,2 0 0 0 -2,-2 h-3 M3,16 v3 a2,2 0 0 0 2,2 h3 M16,21 h3 a2,2 0 0 0 2,-2 v-3");
    public static Geometry OtherScreen { get; } = G("M4,4 h16 a2,2 0 0 1 2,2 v8 a2,2 0 0 1 -2,2 H4 a2,2 0 0 1 -2,-2 V6 a2,2 0 0 1 2,-2 Z M8,20 h8 M12,16 v4 M8,10 h7 M12.5,7.5 L15,10 l-2.5,2.5");
    public static Geometry ArrowLeft { get; } = G("M12,19 l-7,-7 l7,-7 M19,12 H5");
    public static Geometry Type { get; } = G("M4,7 V4 h16 v3 M9,20 h6 M12,4 v16");
    public static Geometry Terminal { get; } = G("M4,17 l6,-6 l-6,-6 M12,19 h8");
    public static Geometry Scissors { get; } = G("M6,3 a3,3 0 1 1 0,6 a3,3 0 0 1 0,-6 Z M6,15 a3,3 0 1 1 0,6 a3,3 0 0 1 0,-6 Z M20,4 L8.12,15.88 M14.47,14.48 L20,20 M8.12,8.12 L12,12");
    public static Geometry Star { get; } = G("M12,2 l3.1,6.3 l6.9,1 l-5,4.9 l1.2,6.8 L12,17.8 L5.8,21 l1.2,-6.8 l-5,-4.9 l6.9,-1 Z");
    public static Geometry Home { get; } = G("M3,10 L12,3 L21,10 V20 a1,1 0 0 1 -1,1 H15 V14 H9 V21 H4 a1,1 0 0 1 -1,-1 Z");
    public static Geometry Mail { get; } = G("M4,4 H20 a2,2 0 0 1 2,2 V18 a2,2 0 0 1 -2,2 H4 a2,2 0 0 1 -2,-2 V6 a2,2 0 0 1 2,-2 Z M22,7 L12,13 L2,7");
    public static Geometry Heart { get; } = G("M19,14 c1.49,-1.46 3,-3.21 3,-5.5 A5.5,5.5 0 0 0 16.5,3 c-1.76,0 -3,0.5 -4.5,2 c-1.5,-1.5 -2.74,-2 -4.5,-2 A5.5,5.5 0 0 0 2,8.5 c0,2.3 1.5,4.05 3,5.5 l7,7 Z");
    public static Geometry Bookmark { get; } = G("M19,21 l-7,-4 l-7,4 V5 a2,2 0 0 1 2,-2 h10 a2,2 0 0 1 2,2 Z");
    public static Geometry Code { get; } = G("M16,18 l6,-6 l-6,-6 M8,6 l-6,6 l6,6");
    public static Geometry ScanText { get; } = G("M3,7 V5 a2,2 0 0 1 2,-2 h2 M17,3 h2 a2,2 0 0 1 2,2 v2 M21,17 v2 a2,2 0 0 1 -2,2 h-2 M7,21 H5 a2,2 0 0 1 -2,-2 v-2 M7,8 h8 M7,12 h10 M7,16 h6");
    public static Geometry QrCode { get; } = G("M4,3 h3 a1,1 0 0 1 1,1 v3 a1,1 0 0 1 -1,1 H4 a1,1 0 0 1 -1,-1 V4 a1,1 0 0 1 1,-1 Z M17,3 h3 a1,1 0 0 1 1,1 v3 a1,1 0 0 1 -1,1 h-3 a1,1 0 0 1 -1,-1 V4 a1,1 0 0 1 1,-1 Z M4,16 h3 a1,1 0 0 1 1,1 v3 a1,1 0 0 1 -1,1 H4 a1,1 0 0 1 -1,-1 v-3 a1,1 0 0 1 1,-1 Z M21,16 h-3 a2,2 0 0 0 -2,2 v3 M21,21 v.01 M12,7 v3 a2,2 0 0 1 -2,2 H7 M3,12 h.01 M12,3 h.01 M12,16 v.01 M16,12 h1 M21,12 v.01 M12,21 v-1");
    public static Geometry Pipette { get; } = G("M12,9 L3.586,17.414 A2,2 0 0 0 3,18.828 v1.344 a2,2 0 0 1 -0.586,1.414 A2,2 0 0 1 3.828,21 h1.344 a2,2 0 0 0 1.414,-0.586 L15,12 M18,9 l0.4,0.4 a1,1 0 1 1 -3,3 l-3.8,-3.8 a1,1 0 1 1 3,-3 l0.4,0.4 l3.4,-3.4 a1,1 0 1 1 3,3 Z M2,22 l0.414,-0.414");
    public static Geometry Gamepad { get; } = G("M6,12 h4 M8,10 v4 M15,13 h.01 M18,11 h.01 M17.32,5 H6.68 a4,4 0 0 0 -3.98,3.59 c-.01,.05 -.02,.1 -.02,.15 C2.6,9.42 2,14.46 2,16 a3,3 0 0 0 3,3 c1,0 1.5,-.5 2,-1 l1.41,-1.41 A2,2 0 0 1 9.83,16 h4.34 a2,2 0 0 1 1.41,.59 L17,18 c.5,.5 1,1 2,1 a3,3 0 0 0 3,-3 c0,-1.55 -.6,-6.58 -.68,-7.26 c-.01,-.05 -.02,-.1 -.02,-.15 A4,4 0 0 0 17.32,5 Z");

    // The frozen screen's markup tools (Frozen screen v1).
    public static Geometry Copy { get; } = G("M10,8 H20 a2,2 0 0 1 2,2 V20 a2,2 0 0 1 -2,2 H10 a2,2 0 0 1 -2,-2 V10 a2,2 0 0 1 2,-2 Z M4,16 c-1.1,0 -2,-0.9 -2,-2 V4 c0,-1.1 0.9,-2 2,-2 h10 c1.1,0 2,0.9 2,2");
    public static Geometry Circle { get; } = G("M12,2 a10,10 0 1 0 0,20 a10,10 0 1 0 0,-20 Z");
    public static Geometry Crop { get; } = G("M6,2 v14 a2,2 0 0 0 2,2 h14 M18,22 V8 a2,2 0 0 0 -2,-2 H2");
    public static Geometry Eraser { get; } = G("M21,21 H8 a2,2 0 0 1 -1.42,-0.587 l-3.994,-3.999 a2,2 0 0 1 0,-2.828 l10,-10 a2,2 0 0 1 2.829,0 l5.999,6 a2,2 0 0 1 0,2.828 L12.834,21 M5.082,11.09 l8.828,8.828");
    public static Geometry Highlighter { get; } = G("M9,11 l-6,6 v3 h9 l3,-3 M22,12 l-4.6,4.6 a2,2 0 0 1 -2.8,0 l-5.2,-5.2 a2,2 0 0 1 0,-2.8 L14,4");
    public static Geometry MoveUpRight { get; } = G("M13,5 H19 V11 M19,5 L5,19");
    public static Geometry Redo { get; } = G("M15,14 l5,-5 l-5,-5 M20,9 H9.5 A5.5,5.5 0 0 0 4,14.5 A5.5,5.5 0 0 0 9.5,20 H13");

    // The Capture panel's modes and its Delay (designs/capture-panel v1).
    public static Geometry SquareDashed { get; } = G("M5,3 a2,2 0 0 0 -2,2 M19,3 a2,2 0 0 1 2,2 M21,19 a2,2 0 0 1 -2,2 M5,21 a2,2 0 0 1 -2,-2 M9,3 h1 M9,21 h1 M14,3 h1 M14,21 h1 M3,9 v1 M21,9 v1 M3,14 v1 M21,14 v1");
    public static Geometry Lasso { get; } = G("M3.704,14.467 a10,8 0 1 1 3.115,2.375 M7,22 a5,5 0 0 1 -2,-3.994 M7,16 a2,2 0 1 0 -4,0 a2,2 0 1 0 4,0 Z");
    public static Geometry RotateCcwClock { get; } = G("M3,12 a9,9 0 1 0 9,-9 a9.75,9.75 0 0 0 -6.74,2.74 L3,8 M3,3 v5 h5 M12,7 v5 l4,2");
    // Port manager (wave 3).
    public static Geometry Network { get; } = G("M17,16 H21 a1,1 0 0 1 1,1 V21 a1,1 0 0 1 -1,1 H17 a1,1 0 0 1 -1,-1 V17 a1,1 0 0 1 1,-1 Z M3,16 H7 a1,1 0 0 1 1,1 V21 a1,1 0 0 1 -1,1 H3 a1,1 0 0 1 -1,-1 V17 a1,1 0 0 1 1,-1 Z M10,2 H14 a1,1 0 0 1 1,1 V7 a1,1 0 0 1 -1,1 H10 a1,1 0 0 1 -1,-1 V3 a1,1 0 0 1 1,-1 Z M5,16 v-3 a1,1 0 0 1 1,-1 h12 a1,1 0 0 1 1,1 v3 M12,12 V8");
    public static Geometry CircleCheck { get; } = G("M12,2 a10,10 0 1 0 0,20 a10,10 0 1 0 0,-20 Z M9,12 l2,2 l4,-4");
    public static Geometry Trash2 { get; } = G("M3,6 H21 M19,6 V20 c0,1 -1,2 -2,2 H7 c-1,0 -2,-1 -2,-2 V6 M8,6 V4 c0,-1 1,-2 2,-2 h4 c1,0 2,1 2,2 v2 M10,11 V17 M14,11 V17");
    public static Geometry CircleAlert { get; } = G("M12,2 a10,10 0 1 0 0,20 a10,10 0 1 0 0,-20 Z M12,8 V12 M12,16 h0.01");
    public static Geometry LoaderCircle { get; } = G("M21,12 a9,9 0 1 1 -6.219,-8.56");
    public static Geometry Timer { get; } = G("M10,2 h4 M12,14 l3,-3 M20,14 a8,8 0 1 0 -16,0 a8,8 0 1 0 16,0 Z");

    private static readonly FrozenDictionary<string, Geometry> ByKey = typeof(LucideIcons)
        .GetProperties(BindingFlags.Public | BindingFlags.Static)
        .Where(p => p.PropertyType == typeof(Geometry))
        .ToFrozenDictionary(p => p.Name, p => (Geometry)p.GetValue(null)!, StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<Geometry, string> ByGeometry = ByKey.ToFrozenDictionary(p => p.Value, p => p.Key);

    /// <summary>The key of one of these icons (Quick actions' commands); "LayoutGrid" for any other geometry.</summary>
    public static string KeyOf(Geometry geometry) => ByGeometry.GetValueOrDefault(geometry, nameof(LayoutGrid));

    /// <summary>Resolves an icon key (a property name, case-insensitive) from a module descriptor. Unknown keys get <see cref="LayoutGrid"/>.</summary>
    public static Geometry Get(string? key) =>
        key is not null && ByKey.TryGetValue(key, out var geometry) ? geometry : LayoutGrid;

    /// <summary>Hopper's device-kind lookup, kept for the Phase 3 audio views.</summary>
    public static Geometry ForKind(string? kind) => kind switch
    {
        "monitor" => Monitor,
        "headphones" => Headphones,
        "earbuds" => Earbuds,
        "mic" => Mic,
        "video" => Video,
        _ => Speaker,
    };
}
