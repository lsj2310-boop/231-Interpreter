// 231 통역 - Core: 번역, 이어폰 감지
// Made by Lee Sang Il
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Interp231
{
    // ───────────────────────── 이어폰 감지 (기본 출력 장치) ─────────────────────────
    static class AudioOut
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDeviceEnumeratorCo { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice dev);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, out IntPtr iface);
            [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        }

        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            [PreserveSig] int GetCount(out int c);
            [PreserveSig] int GetAt(int i, out PROPERTYKEY k);
            [PreserveSig] int GetValue(ref PROPERTYKEY k, out PROPVARIANT v);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct PROPERTYKEY { public Guid fmtid; public int pid; }

        [StructLayout(LayoutKind.Explicit, Size = 24)]
        struct PROPVARIANT
        {
            [FieldOffset(0)] public ushort vt;
            [FieldOffset(8)] public uint ui;
            [FieldOffset(8)] public IntPtr p;
        }

        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT v);

        static readonly string[] Words = { "headphone", "headset", "earphone", "earbud", "buds", "airpods", "hands-free", "handsfree", "헤드폰", "헤드셋", "이어폰", "이어버드" };

        // 반환: 장치 이름 (없으면 null), headphones = 이어폰/헤드폰 여부
        public static string Detect(out bool headphones)
        {
            headphones = false;
            try
            {
                IMMDeviceEnumerator en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
                IMMDevice dev;
                if (en.GetDefaultAudioEndpoint(0, 1, out dev) != 0 || dev == null) return null;
                IPropertyStore ps;
                if (dev.OpenPropertyStore(0, out ps) != 0) return null;
                string name = null;
                PROPERTYKEY kName = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
                PROPVARIANT v;
                if (ps.GetValue(ref kName, out v) == 0)
                {
                    if (v.vt == 31 && v.p != IntPtr.Zero) name = Marshal.PtrToStringUni(v.p);
                    PropVariantClear(ref v);
                }
                PROPERTYKEY kForm = new PROPERTYKEY { fmtid = new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), pid = 0 };
                if (ps.GetValue(ref kForm, out v) == 0)
                {
                    if (v.vt == 19 && (v.ui == 3 || v.ui == 5)) headphones = true;   // 3 Headphones, 5 Headset
                    PropVariantClear(ref v);
                }
                if (!headphones && name != null)
                {
                    string n = name.ToLowerInvariant();
                    foreach (string w in Words) if (n.Contains(w)) { headphones = true; break; }
                }
                Marshal.ReleaseComObject(ps);
                Marshal.ReleaseComObject(dev);
                Marshal.ReleaseComObject(en);
                return name;
            }
            catch { return null; }
        }
    }

}
