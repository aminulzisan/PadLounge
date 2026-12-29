using System;
using System.Threading;
using System.Windows.Automation;
using PadLounge.Core;

namespace PadLounge.Control
{
    /// <summary>
    /// After a click, checks whether it landed in a text box so the keyboard can open by itself.
    /// Accessibility calls can stall when the target app is busy, so they run on a worker and are dropped if one is pending.
    /// </summary>
    internal static class TextFieldDetector
    {
        static int _busy;

        /// <summary>Calls back with the text box's bounds in physical pixels.</summary>
        public static void CheckAfterClick(Action<Native.RECT> found)
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            Native.GetCursorPos(out var click);
            var worker = new Thread(() =>
            {
                try
                {
                    Thread.Sleep(140);          // let the app move its focus first
                    if (WindowManager.IsOwn(WindowManager.Front)) return;
                    var element = AutomationElement.FocusedElement;
                    if (element == null || !IsEditable(element)) return;
                    var b = element.Current.BoundingRectangle;
                    if (b.IsEmpty) return;
                    var rect = new Native.RECT((int)b.Left, (int)b.Top, (int)b.Right, (int)b.Bottom);
                    if (rect.Contains(click)) found(rect);
                }
                catch (Exception ex) when (ex is ElementNotAvailableException || ex is InvalidOperationException || ex is TimeoutException
                    || ex is System.Runtime.InteropServices.COMException || ex is UnauthorizedAccessException) { }
                catch (Exception ex) { Log.Error("Text box check", ex); }
                finally { Interlocked.Exchange(ref _busy, 0); }
            })
            { IsBackground = true, Name = "Text box check" };
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
        }

        static bool IsEditable(AutomationElement element)
        {
            var info = element.Current;
            if (!info.IsEnabled) return false;
            var type = info.ControlType;
            var readOnly = element.TryGetCurrentPattern(ValuePattern.Pattern, out var p) ? ((ValuePattern)p).Current.IsReadOnly : (bool?)null;
            if (type == ControlType.Edit || type == ControlType.ComboBox) return readOnly != true;
            // A web page is also a "document", but a read-only one.
            return type == ControlType.Document && readOnly == false;
        }
    }
}
