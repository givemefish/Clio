Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class Scale {
  [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint f, out uint p, out uint m);
  [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint f, ref uint p, byte[] paths, ref uint m, byte[] modes, IntPtr t);
  [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(byte[] b);
  [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(byte[] b);
  static byte[] Packet(int type, int size, byte[] path) {
    var b = new byte[size];
    BitConverter.GetBytes(type).CopyTo(b, 0); BitConverter.GetBytes(size).CopyTo(b, 4);
    Array.Copy(path, 0, b, 8, 12); return b;
  }
  public static string To125() {
    uint p, m; GetDisplayConfigBufferSizes(2, out p, out m);
    var paths = new byte[72 * p]; var modes = new byte[64 * m];
    int r = QueryDisplayConfig(2, ref p, paths, ref m, modes, IntPtr.Zero);
    if (r != 0) return "query " + r;
    var g = Packet(-3, 32, paths); r = DisplayConfigGetDeviceInfo(g);
    if (r != 0) return "get " + r;
    int min = BitConverter.ToInt32(g, 20), cur = BitConverter.ToInt32(g, 24), max = BitConverter.ToInt32(g, 28);
    var s = Packet(-4, 24, paths); BitConverter.GetBytes(min + 1).CopyTo(s, 20);
    r = DisplayConfigSetDeviceInfo(s);
    return "min " + min + " cur " + cur + " max " + max + " set " + r;
  }
}
'@
[Scale]::To125()
Start-Sleep 2
