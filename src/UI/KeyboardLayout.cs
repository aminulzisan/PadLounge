using System;
using System.Collections.Generic;
using System.Linq;
using PadLounge.Control;

namespace PadLounge.UI
{
    internal enum KeyKind { Character, Shift, Backspace, Enter, Space, CaretLeft, CaretRight, Page, Close, Command }
    internal enum KeyPage { Letters, Symbols, Accents, Shortcuts }

    internal sealed class KeyDef
    {
        public KeyKind Kind;
        public string Text;              // what it types, or its label
        public string Upper;             // what it types with shift
        public double Width = 1;
        public KeyPage Target;
        public ushort Vk;
        public ushort[] Modifiers = Array.Empty<ushort>();
    }

    /// <summary>Which keys are where, and how the selection moves between them. Every row is twelve units wide.</summary>
    internal static class KeyboardLayout
    {
        public const double Units = 12;
        public static readonly string[] Names = { "QWERTY", "QWERTZ", "AZERTY" };

        public static KeyDef[][] Rows(KeyPage page, string layout, bool shortcuts) => page switch
        {
            KeyPage.Symbols => new[]
            {
                Row(Chars("!\"#$%&/()="), Backspace()),
                Row(Chars("[]{}<>\\|~^`°")),
                Row(Chars("@€£¥§+-*_:"), Enter(2)),
                Row(Go("áéî", KeyPage.Accents), Chars(";:'\",.?!…•")),
                Bottom("ABC", KeyPage.Letters, shortcuts),
            },
            KeyPage.Accents => new[]
            {
                Row(Chars("àáâãäåæçèé"), Backspace()),
                Row(Chars("êëìíîïñòóôõö")),
                Row(Chars("øœßùúûüýÿ¿"), Enter(2)),
                Row(ShiftKey(), Chars("¡«»“”‘’–—·")),
                Bottom("ABC", KeyPage.Letters, shortcuts),
            },
            KeyPage.Shortcuts => new[]
            {
                Enumerable.Range(1, 12).SelectMany(n => Command("F" + n, (ushort)(0x6F + n), 1)).ToArray(),
                Row(Command("Esc", Vk.Escape), Command("Tab", Vk.Tab), Command("Shift Tab", Vk.Tab, 2, Vk.Shift), Command("Delete", Vk.Delete), Command("Home", 0x24), Command("End", 0x23)),
                Row(Command("Copy", 'C', 2, Vk.Ctrl), Command("Cut", 'X', 2, Vk.Ctrl), Command("Paste", 'V', 2, Vk.Ctrl), Command("Select all", 'A', 2, Vk.Ctrl), Command("Undo", 'Z', 2, Vk.Ctrl), Command("Redo", 'Y', 2, Vk.Ctrl)),
                Row(Command("Save", 'S', 2, Vk.Ctrl), Command("Find", 'F', 2, Vk.Ctrl), Command("New tab", 'T', 2, Vk.Ctrl), Command("Close tab", 'W', 2, Vk.Ctrl), Command("Reload", 'R', 2, Vk.Ctrl), Command("Address", 'L', 2, Vk.Ctrl)),
                Row(Go("ABC", KeyPage.Letters), Command("Up", Vk.Up, 1), Command("Down", Vk.Down, 1), Command("Page up", Vk.PageUp), Command("Page down", Vk.PageDown), Command("Tasks", Vk.Escape, 2, Vk.Ctrl, Vk.Shift), Close()),
            },
            _ => Letters(layout, shortcuts),
        };

        static KeyDef[][] Letters(string layout, bool shortcuts)
        {
            var bottom = Bottom("&123", KeyPage.Symbols, shortcuts);
            return layout switch
            {
                "QWERTZ" => new[]
                {
                    Row(Chars("1234567890"), Backspace()), Row(Chars("qwertzuiopüß")), Row(Chars("asdfghjklöä"), Enter(1)),
                    Row(ShiftKey(), Chars("yxcvbnm,.-")), bottom,
                },
                "AZERTY" => new[]
                {
                    Row(Chars("1234567890"), Backspace()), Row(Chars("azertyuiopéè")), Row(Chars("qsdfghjklm"), Enter(2)),
                    Row(ShiftKey(), Chars("wxcvbn'àç.")), bottom,
                },
                _ => new[]
                {
                    Row(Chars("1234567890"), Backspace()), Row(Chars("qwertyuiop-'")), Row(Chars("asdfghjkl@"), Enter(2)),
                    Row(ShiftKey(), Chars("zxcvbnm,.?")), bottom,
                },
            };
        }

        static KeyDef[] Bottom(string label, KeyPage page, bool shortcuts) => shortcuts
            ? Row(Go(label, page), Go("Ctrl", KeyPage.Shortcuts), Caret(KeyKind.CaretLeft), new[] { new KeyDef { Kind = KeyKind.Space, Text = "space", Width = 4 } }, Caret(KeyKind.CaretRight), Close())
            : Row(Go(label, page), Caret(KeyKind.CaretLeft), new[] { new KeyDef { Kind = KeyKind.Space, Text = "space", Width = 8 } }, Caret(KeyKind.CaretRight));

        static KeyDef[] Row(params IEnumerable<KeyDef>[] parts) => parts.SelectMany(p => p).ToArray();
        static IEnumerable<KeyDef> Chars(string s) => s.Select(c => new KeyDef { Kind = KeyKind.Character, Text = c.ToString(), Upper = Raise(c) });
        // ß and ÿ have no everyday capital, so they stay as they are.
        static string Raise(char c) => c is 'ß' or 'ÿ' ? c.ToString() : char.ToUpperInvariant(c).ToString();
        static KeyDef[] One(KeyDef k) => new[] { k };
        static KeyDef[] Backspace() => One(new KeyDef { Kind = KeyKind.Backspace, Width = 2 });
        static KeyDef[] Enter(double width) => One(new KeyDef { Kind = KeyKind.Enter, Width = width });
        static KeyDef[] ShiftKey() => One(new KeyDef { Kind = KeyKind.Shift, Width = 2 });
        static KeyDef[] Close() => One(new KeyDef { Kind = KeyKind.Close, Text = "Close", Width = 2 });
        static KeyDef[] Caret(KeyKind kind) => One(new KeyDef { Kind = kind });
        static KeyDef[] Go(string label, KeyPage page) => One(new KeyDef { Kind = KeyKind.Page, Text = label, Target = page, Width = 2 });
        static KeyDef[] Command(string label, ushort vk, double width = 2, params ushort[] modifiers) =>
            One(new KeyDef { Kind = KeyKind.Command, Text = label, Vk = vk, Modifiers = modifiers, Width = width });

        public static double Left(KeyDef[] row, int column) { double x = 0; for (int i = 0; i < column; i++) x += row[i].Width; return x; }
        public static double Middle(KeyDef[] row, int column) => Left(row, column) + row[column].Width / 2;

        /// <summary>The key in a row whose centre is under a horizontal position.</summary>
        public static int ColumnAt(KeyDef[] row, double x)
        {
            double edge = 0;
            for (int i = 0; i < row.Length; i++) { edge += row[i].Width; if (x < edge - 1e-6) return i; }
            return row.Length - 1;
        }

        /// <summary>
        /// Moves one key, wrapping at the edges. <paramref name="x"/> remembers the horizontal position,
        /// so going up through a wide key and back down returns to the key you came from.
        /// </summary>
        public static void Move(KeyDef[][] rows, ref int row, ref int column, ref double x, int dx, int dy)
        {
            if (dx != 0)
            {
                column = (column + dx + rows[row].Length) % rows[row].Length;
                x = Middle(rows[row], column);
            }
            if (dy != 0)
            {
                row = (row + dy + rows.Length) % rows.Length;
                column = ColumnAt(rows[row], x);
            }
        }
    }
}
