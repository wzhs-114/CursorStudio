using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace CursorStudio {
// Only the tray process runs the guard. It compares shared Win32 system cursors,
// not the current window's cursor (which an application can legitimately draw itself).
sealed class CursorGuard {
 readonly CursorImages images=new CursorImages();

 public bool Reconcile(Theme theme,int pixels){
  var paths=Native.Paths(theme);
  bool changed=!Native.SavedMatches(theme,paths);
  if(changed)Native.Apply(theme);
  if(Native.LiveSize()!=pixels){Native.SetSize(pixels);changed=true;}
  string role=images.FindMismatch(paths);
  if(role!=null){
   Native.Reload();
   if(Native.LiveSize()!=pixels)Native.SetSize(pixels);
   string remaining=images.FindMismatch(paths);
   if(remaining!=null||Native.LiveSize()!=pixels)throw new InvalidOperationException(L.T("无法恢复实际加载的系统指针：")+(remaining??role));
   changed=true;
  }
  return changed;
 }
}

sealed class CursorImages {
 [StructLayout(LayoutKind.Sequential)]struct IconInfo {public int Icon;public uint X,Y;public IntPtr Mask,Color;}
 [StructLayout(LayoutKind.Sequential)]struct BitmapInfo {public int Type,Width,Height,Stride;public ushort Planes,Bits;public IntPtr Data;}
 [DllImport("user32.dll")]static extern bool GetIconInfo(IntPtr cursor,out IconInfo info);
 [DllImport("gdi32.dll",EntryPoint="GetObjectW")]static extern int GetBitmap(IntPtr bitmap,int size,out BitmapInfo info);
 [DllImport("gdi32.dll")]static extern int GetBitmapBits(IntPtr bitmap,int size,[Out]byte[] bytes);
 [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr bitmap);
 static readonly int InfoSize=Marshal.SizeOf(typeof(BitmapInfo));
 byte[] left=new byte[0],right=new byte[0];

 public string FindMismatch(Dictionary<string,string> paths){
  for(int i=0;i<Native.Roles.Length;i++){
   string role=Native.Roles[i],path=paths[role];
   // Windows exposes IDC_PERSON but does not apply this role's saved file on reload.
   // Keep its saved path protected without treating the built-in live graphic as drift.
   if(role=="Person")continue;
   // Empty roles are left to Windows and have no file to compare against.
   if(path!=""&&!Matches(Native.Ids[i],path))return role;
  }
  return null;
 }
 bool Matches(int id,string path){
  IconInfo actual;
  if(!GetIconInfo(Native.LoadCursorW(IntPtr.Zero,new IntPtr(id)),out actual))return false;
  try{
   BitmapInfo size;
   if(GetBitmap(actual.Color!=IntPtr.Zero?actual.Color:actual.Mask,InfoSize,out size)==0)return false;
   int height=actual.Color!=IntPtr.Zero?size.Height:size.Height/2; // monochrome AND/XOR masks are stacked
   IntPtr cursor=Native.LoadImageW(IntPtr.Zero,path,2,size.Width,height,16);
   if(cursor==IntPtr.Zero)return false;
   try{
    IconInfo expected;
    if(!GetIconInfo(cursor,out expected))return false;
    try{return actual.X==expected.X&&actual.Y==expected.Y&&SameBitmap(actual.Color,expected.Color)&&SameBitmap(actual.Mask,expected.Mask);}
    finally{Free(expected);}
   }finally{Native.DestroyCursor(cursor);}
  }finally{Free(actual);}
 }
 static void Free(IconInfo info){if(info.Color!=IntPtr.Zero)DeleteObject(info.Color);if(info.Mask!=IntPtr.Zero)DeleteObject(info.Mask);}
 bool SameBitmap(IntPtr a,IntPtr b){
  if(a==IntPtr.Zero||b==IntPtr.Zero)return a==b;
  BitmapInfo x,y;
  if(GetBitmap(a,InfoSize,out x)==0||GetBitmap(b,InfoSize,out y)==0||x.Width!=y.Width||x.Height!=y.Height||x.Stride!=y.Stride||x.Planes!=y.Planes||x.Bits!=y.Bits)return false;
  int count=checked(x.Stride*x.Height);
  if(left.Length<count){left=new byte[count];right=new byte[count];}
  if(GetBitmapBits(a,count,left)!=count||GetBitmapBits(b,count,right)!=count)return false;
  for(int i=0;i<count;i++)if(left[i]!=right[i])return false;
  return true;
 }
}
}
