using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace Cadoryx.Ava.Controls;

/// <summary>
/// Printing on Windows through the system's print dialog and GDI, for what WPF printed with its PrintDialog and XPS: Avalonia has no
/// printing of its own. A job is begun with <see cref="Begin"/> (the dialog; null when the user gives up), takes pages as 32-bit BGRA
/// pictures drawn into a rectangle of the paper in device pixels, and is ended with <see cref="End"/>. The paper's size, the printable area
/// and the resolution are those of the printer and paper the user chose.
/// </summary>
public sealed partial class Win32PrintJob : IDisposable
{
    private nint dc;
    private bool started,pageOpen;
    /// <summary>The printer's name.</summary>
    public string PrinterName {get;}
    /// <summary>The whole paper in device pixels (PHYSICALWIDTH/HEIGHT).</summary>
    public int PaperWidth {get;}
    public int PaperHeight {get;}
    /// <summary>Where the printer can print, in device pixels from the paper's top left corner.</summary>
    public int PrintableX {get;}
    public int PrintableY {get;}
    public int PrintableWidth {get;}
    public int PrintableHeight {get;}
    /// <summary>Device pixels per inch.</summary>
    public int DpiX {get;}
    public int DpiY {get;}
    public double PaperWidthMm=>PaperWidth*25.4/DpiX;
    public double PaperHeightMm=>PaperHeight*25.4/DpiY;

    private Win32PrintJob(nint dc,string printer)
    {
        this.dc=dc;PrinterName=printer;
        DpiX=Math.Max(1,GetDeviceCaps(dc,88));DpiY=Math.Max(1,GetDeviceCaps(dc,90));
        PaperWidth=GetDeviceCaps(dc,110);PaperHeight=GetDeviceCaps(dc,111);
        PrintableX=GetDeviceCaps(dc,112);PrintableY=GetDeviceCaps(dc,113);
        PrintableWidth=GetDeviceCaps(dc,8);PrintableHeight=GetDeviceCaps(dc,10);
        if(PaperWidth<=0)PaperWidth=PrintableWidth;if(PaperHeight<=0)PaperHeight=PrintableHeight;
    }

    /// <summary>
    /// Asks for the printer (the system's dialog, owned by <paramref name="owner"/>), with the paper lying when <paramref name="landscape"/>;
    /// null when the user gives up. The document is named <paramref name="title"/> in the printer's queue.
    /// </summary>
    public static Win32PrintJob? Begin(Window? owner,string title,bool landscape=false)
    {
        var dialog=new PrintDialogData{Size=Marshal.SizeOf<PrintDialogData>(),Owner=owner?.TryGetPlatformHandle()?.Handle??0,
            Flags=0x100|0x40000|0x4,// PD_RETURNDC, PD_USEDEVMODECOPIESANDCOLLATE, PD_NOSELECTION
            FromPage=1,ToPage=1,MinPage=1,MaxPage=1,Copies=1};
        if(landscape)dialog.DevMode=LandscapeDevMode();
        if(!PrintDlgW(ref dialog))
        {
            Free(dialog.DevMode);Free(dialog.DevNames);
            int error=CommDlgExtendedError();
            if(error!=0)throw new InvalidOperationException($"The print dialog failed ({error}).");
            return null;
        }
        string printer=PrinterOf(dialog.DevNames);
        Free(dialog.DevMode);Free(dialog.DevNames);
        if(dialog.Dc==0)throw new InvalidOperationException("The printer gave no device context.");
        var job=new Win32PrintJob(dialog.Dc,printer);
        var info=new DocInfo{Size=Marshal.SizeOf<DocInfo>(),Name=title};
        if(StartDocW(job.dc,ref info)<=0){job.Dispose();throw new InvalidOperationException("The print job could not start.");}
        job.started=true;
        return job;
    }

    /// <summary>
    /// Prints one page: <paramref name="bgra"/> (32-bit BGRA, <paramref name="width"/> by <paramref name="height"/>, rows from the top) drawn
    /// into <paramref name="x"/>, <paramref name="y"/>, <paramref name="targetWidth"/>, <paramref name="targetHeight"/> in device pixels
    /// from the paper's top left corner.
    /// </summary>
    public void AddPage(ReadOnlySpan<byte> bgra,int width,int height,int x,int y,int targetWidth,int targetHeight)
    {
        if(!started)throw new ObjectDisposedException(nameof(Win32PrintJob));
        if(bgra.Length<width*height*4)throw new ArgumentException("The picture is smaller than its size.",nameof(bgra));
        if(StartPage(dc)<=0)throw new InvalidOperationException("The printer refused a page.");
        pageOpen=true;
        var header=new BitmapInfoHeader{Size=Marshal.SizeOf<BitmapInfoHeader>(),Width=width,Height=-height,Planes=1,BitCount=32};
        // The paper's origin is the printable area's: StretchDIBits draws in printable coordinates.
        SetStretchBltMode(dc,4); // HALFTONE
        unsafe
        {
            fixed(byte* bits=bgra)
                if(StretchDIBits(dc,x-PrintableX,y-PrintableY,targetWidth,targetHeight,0,0,width,height,(nint)bits,ref header,0,0x00CC0020)==0)
                    throw new InvalidOperationException("The page could not be drawn.");
        }
        if(EndPage(dc)<=0)throw new InvalidOperationException("The printer refused a page.");
        pageOpen=false;
    }
    /// <summary>The largest rectangle with the picture's proportions in the printable area, in its middle (device pixels from the paper's corner).</summary>
    public (int X,int Y,int Width,int Height) Fit(int width,int height)
    {
        double scale=Math.Min((double)PrintableWidth/width,(double)PrintableHeight/height);
        int w=(int)(width*scale),h=(int)(height*scale);
        return(PrintableX+(PrintableWidth-w)/2,PrintableY+(PrintableHeight-h)/2,w,h);
    }
    /// <summary>Sends the job to the printer.</summary>
    public void End()
    {
        if(!started)return;
        if(pageOpen){EndPage(dc);pageOpen=false;}
        EndDoc(dc);started=false;
    }
    public void Dispose()
    {
        if(started){AbortDoc(dc);started=false;}
        if(dc!=0){DeleteDC(dc);dc=0;}
    }

    private static nint LandscapeDevMode()
    {
        // A DEVMODE of the default printer with dmOrientation set; the dialog starts from it.
        int size=Marshal.SizeOf<DevMode>();var memory=GlobalAlloc(0x42,(nuint)size);var pointer=GlobalLock(memory);
        try
        {
            var mode=new DevMode{Size=(ushort)size,Fields=0x1,Orientation=2,SpecVersion=0x0401};
            Marshal.StructureToPtr(mode,pointer,false);
        }
        finally{GlobalUnlock(memory);}
        return memory;
    }
    private static string PrinterOf(nint names)
    {
        if(names==0)return "";
        var pointer=GlobalLock(names);
        try{ushort device=(ushort)Marshal.ReadInt16(pointer,2);return Marshal.PtrToStringUni(pointer+device*2)??"";}
        finally{GlobalUnlock(names);}
    }
    private static void Free(nint memory){if(memory!=0)GlobalFree(memory);}

    [StructLayout(LayoutKind.Sequential,Pack=1)]
    private struct PrintDialogData
    {
        public int Size;public nint Owner,DevMode,DevNames,Dc;public int Flags;
        public ushort FromPage,ToPage,MinPage,MaxPage,Copies;
        public nint Instance,CustomData,PrintHook,SetupHook,PrintTemplate,SetupTemplate,PrintTemplateHandle,SetupTemplateHandle;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct DocInfo{public int Size;public string Name;public string? Output,DataType;public int Type;}
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader{public int Size,Width,Height;public short Planes,BitCount;public int Compression,SizeImage,XPelsPerMeter,YPelsPerMeter,ClrUsed,ClrImportant;}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string DeviceName;
        public ushort SpecVersion,DriverVersion,Size,DriverExtra;public uint Fields;
        public short Orientation,PaperSize,PaperLength,PaperWidth,Scale,Copies,DefaultSource,PrintQuality;
        public short Color,Duplex,YResolution,TTOption,Collate;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string FormName;
        public ushort LogPixels;public uint BitsPerPel,PelsWidth,PelsHeight,DisplayFlags,DisplayFrequency,IcmMethod,IcmIntent,MediaType,DitherType,Reserved1,Reserved2,PanningWidth,PanningHeight;
    }
    [DllImport("comdlg32.dll",CharSet=CharSet.Unicode,SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]private static extern bool PrintDlgW(ref PrintDialogData data);
    [LibraryImport("comdlg32.dll")]private static partial int CommDlgExtendedError();
    [DllImport("gdi32.dll",CharSet=CharSet.Unicode)]private static extern int StartDocW(nint dc,ref DocInfo info);
    [LibraryImport("gdi32.dll")]private static partial int StartPage(nint dc);
    [LibraryImport("gdi32.dll")]private static partial int EndPage(nint dc);
    [LibraryImport("gdi32.dll")]private static partial int EndDoc(nint dc);
    [LibraryImport("gdi32.dll")]private static partial int AbortDoc(nint dc);
    [LibraryImport("gdi32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static partial bool DeleteDC(nint dc);
    [LibraryImport("gdi32.dll")]private static partial int GetDeviceCaps(nint dc,int index);
    [LibraryImport("gdi32.dll")]private static partial int SetStretchBltMode(nint dc,int mode);
    [DllImport("gdi32.dll")]private static extern int StretchDIBits(nint dc,int x,int y,int width,int height,int sourceX,int sourceY,int sourceWidth,int sourceHeight,nint bits,ref BitmapInfoHeader info,uint usage,uint rop);
    [LibraryImport("kernel32.dll")]private static partial nint GlobalAlloc(uint flags,nuint bytes);
    [LibraryImport("kernel32.dll")]private static partial nint GlobalLock(nint memory);
    [LibraryImport("kernel32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static partial bool GlobalUnlock(nint memory);
    [LibraryImport("kernel32.dll")]private static partial nint GlobalFree(nint memory);
}
