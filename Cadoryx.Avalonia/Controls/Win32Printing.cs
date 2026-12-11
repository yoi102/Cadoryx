using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Cadoryx.Db;

namespace Cadoryx.Ava.Controls;

/// <summary>
/// Printing on Windows through the system's print dialog and GDI, for what WPF printed with its PrintDialog and XPS: Avalonia has no
/// printing of its own. A job is begun with <see cref="Begin"/> (the dialog; null when the user gives up) and keeps the settings the dialog
/// returns (<see cref="Settings"/>: printer, copies, colour, two-sided, paper). Each page can have settings of its own: <see cref="Prepare"/>
/// gives the printer a copy of the dialog's settings with the page's paper and orientation (ResetDC) and reads the paper back, as WPF gave
/// each page a print ticket. A page is drawn as 32-bit BGRA pictures in device pixels, whole (<see cref="AddPage"/>) or in bands
/// (<see cref="BeginPage"/>, <see cref="DrawBand"/>, <see cref="EndPage"/>), and the job is sent with <see cref="End"/>. The paper's
/// size, the printable area and the resolution are those of the printer and the page's settings.
/// </summary>
public sealed partial class Win32PrintJob : IDisposable, IDrawingPrintTarget
{
    private nint dc;
    private readonly string title;
    private string? outputFile;
    private bool started,pageOpen;
    /// <summary>The printer's name.</summary>
    public string PrinterName {get;}
    /// <summary>The settings the print dialog returned (a copy); null when it gave none.</summary>
    public PrinterDevMode? Settings {get;}
    /// <summary>The whole paper in device pixels (PHYSICALWIDTH/HEIGHT), for the settings last given to the printer.</summary>
    public int PaperWidth {get;private set;}
    public int PaperHeight {get;private set;}
    /// <summary>Where the printer can print, in device pixels from the paper's top left corner.</summary>
    public int PrintableX {get;private set;}
    public int PrintableY {get;private set;}
    public int PrintableWidth {get;private set;}
    public int PrintableHeight {get;private set;}
    /// <summary>Device pixels per inch.</summary>
    public int DpiX {get;private set;}
    public int DpiY {get;private set;}
    public double PaperWidthMm=>PaperWidth*25.4/DpiX;
    public double PaperHeightMm=>PaperHeight*25.4/DpiY;

    private Win32PrintJob(nint dc,string printer,PrinterDevMode? settings,string title)
    {
        this.dc=dc;PrinterName=printer;Settings=settings;this.title=title;
        ReadCaps();
    }
    private void ReadCaps()
    {
        DpiX=Math.Max(1,GetDeviceCaps(dc,88));DpiY=Math.Max(1,GetDeviceCaps(dc,90));
        PaperWidth=GetDeviceCaps(dc,110);PaperHeight=GetDeviceCaps(dc,111);
        PrintableX=GetDeviceCaps(dc,112);PrintableY=GetDeviceCaps(dc,113);
        PrintableWidth=GetDeviceCaps(dc,8);PrintableHeight=GetDeviceCaps(dc,10);
        if(PaperWidth<=0)PaperWidth=PrintableWidth;if(PaperHeight<=0)PaperHeight=PrintableHeight;
    }

    /// <summary>
    /// Asks for the printer (the system's dialog, owned by <paramref name="owner"/>), with the paper lying when <paramref name="landscape"/>;
    /// null when the user gives up. The document is named <paramref name="title"/> in the printer's queue; it is started with its first page.
    /// </summary>
    public static Win32PrintJob? Begin(Window? owner,string title,bool landscape=false)
    {
        var dialog=new PrintDialogData{Size=Marshal.SizeOf<PrintDialogData>(),Owner=owner?.TryGetPlatformHandle()?.Handle??0,
            Flags=0x100|0x40000|0x4,// PD_RETURNDC, PD_USEDEVMODECOPIESANDCOLLATE, PD_NOSELECTION
            FromPage=1,ToPage=1,MinPage=1,MaxPage=1,Copies=1};
        if(landscape)dialog.DevMode=Global(PrinterDevMode.Create(landscape:true));
        if(!PrintDlgW(ref dialog))
        {
            Free(dialog.DevMode);Free(dialog.DevNames);
            int error=CommDlgExtendedError();
            if(error!=0)throw new CadMessage("Ui.PrintDialogFailed",$"The print dialog failed ({error}).",error).On(new InvalidOperationException($"The print dialog failed ({error})."));
            return null;
        }
        string printer=PrinterOf(dialog.DevNames);
        var settings=SettingsOf(dialog.DevMode);
        Free(dialog.DevMode);Free(dialog.DevNames);
        if(dialog.Dc==0)throw new CadMessage("Ui.PrintNoDeviceContext","The printer gave no device context.").On(new InvalidOperationException("The printer gave no device context."));
        return new Win32PrintJob(dialog.Dc,printer,settings,title);
    }

    /// <summary>
    /// A job on <paramref name="printer"/> with the printer's own default settings, without the dialog, written to <paramref name="outputFile"/>
    /// (a printer that writes files, such as Microsoft Print to PDF, then asks for no name); null when there is no such printer. For the
    /// tests, which print through a real printer's driver what the drawing window prints after its dialog.
    /// </summary>
    internal static Win32PrintJob? ForPrinter(string printer,string title,string outputFile)
    {
        if(!OpenPrinterW(printer,out nint handle,0))return null;
        byte[] settings;
        try
        {
            int size;
            unsafe{size=DocumentPropertiesW(0,handle,printer,null,null,0);}
            if(size<PrinterDevMode.PublicSize)return null;
            settings=new byte[size];
            unsafe
            {
                fixed(byte* o=settings)
                    if(DocumentPropertiesW(0,handle,printer,o,null,0x2)!=1)return null;// DM_OUT_BUFFER; IDOK
            }
        }
        finally{ClosePrinter(handle);}
        nint dc;
        unsafe{fixed(byte* mode=settings)dc=CreateDCW("WINSPOOL",printer,null,mode);}
        if(dc==0)return null;
        return new Win32PrintJob(dc,printer,new PrinterDevMode(settings),title){outputFile=outputFile};
    }

    /// <summary>
    /// Gives the printer <paramref name="settings"/> for the next page (null: keeps the settings it has) and returns its paper as it now is.
    /// The printer's driver first merges the settings with what it can do (DocumentProperties, as WPF's MergeAndValidatePrintTicket), so the
    /// paper returned is the one it will print on, and its scale the one it will print at.
    /// </summary>
    public DrawingPrinterPaper Prepare(PrinterDevMode? settings)
    {
        ObjectDisposedException.ThrowIf(dc==0,this);
        if(pageOpen)throw new InvalidOperationException("A page is being printed.");
        int scale=100;
        if(settings is not null)
        {
            var merged=Validated(settings)??settings;
            if((merged.Fields&DevModeFields.Scale)!=0&&merged.Scale>0)scale=merged.Scale;
            var bytes=merged.ToArray();
            unsafe
            {
                fixed(byte* mode=bytes)
                    if(ResetDCW(dc,mode)==0)throw new CadMessage("Ui.PrintPageSettingsRejected","The printer did not take the page's settings.").On(new InvalidOperationException("The printer did not take the page's settings."));
            }
            ReadCaps();
        }
        return new(PaperWidth,PaperHeight,PrintableX,PrintableY,PrintableWidth,PrintableHeight,DpiX,DpiY,scale);
    }
    /// <summary>The settings as the printer's driver accepts them; null when the driver cannot be asked.</summary>
    private PrinterDevMode? Validated(PrinterDevMode settings)
    {
        if(string.IsNullOrEmpty(PrinterName)||!OpenPrinterW(PrinterName,out nint printer,0))return null;
        try
        {
            int size;
            unsafe{size=DocumentPropertiesW(0,printer,PrinterName,null,null,0);}
            if(size<PrinterDevMode.PublicSize)return null;
            var input=settings.ToArray();var output=new byte[Math.Max(size,input.Length)];
            unsafe
            {
                fixed(byte* o=output)fixed(byte* i=input)
                    if(DocumentPropertiesW(0,printer,PrinterName,o,i,0x2|0x8)!=1)return null;// DM_OUT_BUFFER | DM_IN_BUFFER; IDOK
            }
            return new PrinterDevMode(output);
        }
        catch(ArgumentException){return null;}
        finally{ClosePrinter(printer);}
    }

    /// <summary>
    /// Prints one page: <paramref name="bgra"/> (32-bit BGRA, <paramref name="width"/> by <paramref name="height"/>, rows from the top) drawn
    /// into <paramref name="x"/>, <paramref name="y"/>, <paramref name="targetWidth"/>, <paramref name="targetHeight"/> in device pixels
    /// from the paper's top left corner.
    /// </summary>
    public void AddPage(ReadOnlySpan<byte> bgra,int width,int height,int x,int y,int targetWidth,int targetHeight)
    {
        BeginPage();
        DrawBand(bgra,width,height,x,y,targetWidth,targetHeight);
        EndPage();
    }
    /// <summary>Starts a page on the paper of the settings last prepared (and the document, with its first page).</summary>
    public void BeginPage()
    {
        ObjectDisposedException.ThrowIf(dc==0,this);
        if(pageOpen)throw new InvalidOperationException("A page is being printed.");
        if(!started)
        {
            var info=new DocInfo{Size=Marshal.SizeOf<DocInfo>(),Name=title,Output=outputFile};
            if(StartDocW(dc,ref info)<=0)throw new CadMessage("Ui.PrintJobStartFailed","The print job could not start.").On(new InvalidOperationException("The print job could not start."));
            started=true;
        }
        if(StartPage(dc)<=0)throw new CadMessage("Ui.PrintPageRefused","The printer refused a page.").On(new InvalidOperationException("The printer refused a page."));
        pageOpen=true;
        SetStretchBltMode(dc,4); // HALFTONE, which needs the brush origin set after it
        SetBrushOrgEx(dc,0,0,0);
    }
    /// <summary>Draws a part of the page: a BGRA picture into a rectangle of the paper in device pixels (see <see cref="AddPage"/>).</summary>
    public void DrawBand(ReadOnlySpan<byte> bgra,int width,int height,int x,int y,int targetWidth,int targetHeight)
    {
        if(!pageOpen)throw new InvalidOperationException("No page is being printed.");
        if(bgra.Length<(long)width*height*4)throw new ArgumentException("The picture is smaller than its size.",nameof(bgra));
        var header=new BitmapInfoHeader{Size=Marshal.SizeOf<BitmapInfoHeader>(),Width=width,Height=-height,Planes=1,BitCount=32};
        // The paper's origin is the printable area's: StretchDIBits draws in printable coordinates.
        unsafe
        {
            fixed(byte* bits=bgra)
                if(StretchDIBits(dc,x-PrintableX,y-PrintableY,targetWidth,targetHeight,0,0,width,height,(nint)bits,ref header,0,0x00CC0020)==0)
                    throw new CadMessage("Ui.PrintPageDrawFailed","The page could not be drawn.").On(new InvalidOperationException("The page could not be drawn."));
        }
    }
    /// <summary>Ends the page begun with <see cref="BeginPage"/>.</summary>
    public void EndPage()
    {
        if(!pageOpen)return;
        pageOpen=false;
        if(EndPage(dc)<=0)throw new CadMessage("Ui.PrintPageRefused","The printer refused a page.").On(new InvalidOperationException("The printer refused a page."));
    }
    /// <summary>The largest rectangle with the picture's proportions in the printable area, in its middle (device pixels from the paper's corner).</summary>
    public (int X,int Y,int Width,int Height) Fit(int width,int height)
    {
        double scale=Math.Min((double)PrintableWidth/width,(double)PrintableHeight/height);
        int w=(int)(width*scale),h=(int)(height*scale);
        return(PrintableX+(PrintableWidth-w)/2,PrintableY+(PrintableHeight-h)/2,w,h);
    }
    /// <summary>Sends the job to the printer; a job without pages is never started.</summary>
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

    private static PrinterDevMode? SettingsOf(nint memory)
    {
        if(memory==0)return null;
        var pointer=GlobalLock(memory);
        if(pointer==0)return null;
        try
        {
            int size=checked((int)GlobalSize(memory));
            if(size<PrinterDevMode.PublicSize)return null;
            var bytes=new byte[size];Marshal.Copy(pointer,bytes,0,size);
            return new PrinterDevMode(bytes);
        }
        catch(ArgumentException){return null;}
        finally{GlobalUnlock(memory);}
    }
    private static nint Global(PrinterDevMode mode)
    {
        var bytes=mode.ToArray();
        var memory=GlobalAlloc(0x42,(nuint)bytes.Length);var pointer=GlobalLock(memory);
        try{Marshal.Copy(bytes,0,pointer,bytes.Length);}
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
    [DllImport("comdlg32.dll",CharSet=CharSet.Unicode,SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]private static extern bool PrintDlgW(ref PrintDialogData data);
    [LibraryImport("comdlg32.dll")]private static partial int CommDlgExtendedError();
    [DllImport("gdi32.dll",CharSet=CharSet.Unicode)]private static extern int StartDocW(nint dc,ref DocInfo info);
    [LibraryImport("gdi32.dll")]private static partial int StartPage(nint dc);
    [LibraryImport("gdi32.dll")]private static partial int EndPage(nint dc);
    [LibraryImport("gdi32.dll")]private static partial int EndDoc(nint dc);
    [LibraryImport("gdi32.dll")]private static partial int AbortDoc(nint dc);
    [LibraryImport("gdi32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static partial bool DeleteDC(nint dc);
    [LibraryImport("gdi32.dll",EntryPoint="CreateDCW",StringMarshalling=StringMarshalling.Utf16)]
    private static unsafe partial nint CreateDCW(string driver,string device,string? port,byte* devMode);
    [LibraryImport("gdi32.dll")]private static partial int GetDeviceCaps(nint dc,int index);
    [LibraryImport("gdi32.dll")]private static unsafe partial nint ResetDCW(nint dc,byte* devMode);
    [LibraryImport("gdi32.dll")]private static partial int SetStretchBltMode(nint dc,int mode);
    [LibraryImport("gdi32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static partial bool SetBrushOrgEx(nint dc,int x,int y,nint previous);
    [DllImport("gdi32.dll")]private static extern int StretchDIBits(nint dc,int x,int y,int width,int height,int sourceX,int sourceY,int sourceWidth,int sourceHeight,nint bits,ref BitmapInfoHeader info,uint usage,uint rop);
    [LibraryImport("winspool.drv",EntryPoint="OpenPrinterW",StringMarshalling=StringMarshalling.Utf16)][return:MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenPrinterW(string name,out nint printer,nint defaults);
    [LibraryImport("winspool.drv")][return:MarshalAs(UnmanagedType.Bool)]private static partial bool ClosePrinter(nint printer);
    [LibraryImport("winspool.drv",EntryPoint="DocumentPropertiesW",StringMarshalling=StringMarshalling.Utf16)]
    private static unsafe partial int DocumentPropertiesW(nint owner,nint printer,string device,byte* output,byte* input,uint mode);
    [LibraryImport("kernel32.dll")]private static partial nint GlobalAlloc(uint flags,nuint bytes);
    [LibraryImport("kernel32.dll")]private static partial nint GlobalLock(nint memory);
    [LibraryImport("kernel32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static partial bool GlobalUnlock(nint memory);
    [LibraryImport("kernel32.dll")]private static partial nuint GlobalSize(nint memory);
    [LibraryImport("kernel32.dll")]private static partial nint GlobalFree(nint memory);
}

/// <summary>The members of a printer's settings (DEVMODE's dmFields) that say which of them are set.</summary>
[Flags]
public enum DevModeFields : uint
{
    None=0,Orientation=0x1,PaperSize=0x2,PaperLength=0x4,PaperWidth=0x8,Scale=0x10,Copies=0x100,FormName=0x10000
}

/// <summary>
/// A printer's settings as Windows keeps them: a DEVMODEW (its public part, 220 bytes) followed by the driver's own part, which is kept as
/// it is. Only the members a page needs are read and written (orientation, paper, scale); the rest — the printer, copies, colour, two-sided
/// and the driver's own choices — stay as the print dialog returned them.
/// </summary>
public sealed class PrinterDevMode
{
    /// <summary>The size of DEVMODEW.</summary>
    public const int PublicSize=220;
    public const short Portrait=1,Landscape=2;
    private readonly byte[] bytes;

    /// <summary>The settings in <paramref name="devMode"/>: dmSize and dmDriverExtra say how much of it is theirs.</summary>
    public PrinterDevMode(ReadOnlySpan<byte> devMode)
    {
        if(devMode.Length<72)throw new ArgumentException("This is not a DEVMODE.",nameof(devMode));
        int size=BinaryPrimitives.ReadUInt16LittleEndian(devMode[68..]),extra=BinaryPrimitives.ReadUInt16LittleEndian(devMode[70..]);
        if(size<PublicSize||size+extra>devMode.Length)throw new ArgumentException("The DEVMODE is shorter than it says.",nameof(devMode));
        bytes=devMode[..(size+extra)].ToArray();
    }
    /// <summary>Settings of the default printer with only the orientation set (the print dialog starts from them).</summary>
    public static PrinterDevMode Create(bool landscape)
    {
        var data=new byte[PublicSize];
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(64),0x0401);// dmSpecVersion
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(68),PublicSize);
        return new PrinterDevMode(data){Fields=DevModeFields.Orientation,Orientation=landscape?Landscape:Portrait};
    }
    /// <summary>A copy, for settings of their own.</summary>
    public PrinterDevMode Clone()=>new(bytes);
    /// <summary>The whole DEVMODE, the driver's part included.</summary>
    public byte[] ToArray()=>(byte[])bytes.Clone();

    /// <summary>The printer's name (dmDeviceName, at most 31 characters).</summary>
    public string DeviceName=>Text(0);
    /// <summary>dmSize, the size of the public part.</summary>
    public int Size=>BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(68));
    /// <summary>dmDriverExtra, the size of the driver's part after it.</summary>
    public int DriverExtra=>BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(70));
    public DevModeFields Fields{get=>(DevModeFields)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(72));set=>BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(72),(uint)value);}
    /// <summary>dmOrientation: <see cref="Portrait"/> or <see cref="Landscape"/>.</summary>
    public short Orientation{get=>Short(76);set=>Short(76,value);}
    /// <summary>dmPaperSize: a DMPAPER_ number, or 0 for the size in <see cref="PaperWidth"/> and <see cref="PaperLength"/>.</summary>
    public short PaperSize{get=>Short(78);set=>Short(78,value);}
    /// <summary>dmPaperLength, the paper's long side upright, in tenths of a millimetre.</summary>
    public short PaperLength{get=>Short(80);set=>Short(80,value);}
    /// <summary>dmPaperWidth, the paper's short side upright, in tenths of a millimetre.</summary>
    public short PaperWidth{get=>Short(82);set=>Short(82,value);}
    /// <summary>dmScale, in per cent.</summary>
    public short Scale{get=>Short(84);set=>Short(84,value);}
    /// <summary>dmCopies.</summary>
    public short Copies{get=>Short(86);set=>Short(86,value);}
    /// <summary>dmFormName, the name of the paper's form.</summary>
    public string FormName{get=>Text(102);set=>Text(102,value);}
    /// <summary>The driver's own part of the settings.</summary>
    public ReadOnlySpan<byte> DriverPart=>bytes.AsSpan(Size,DriverExtra);

    private short Short(int at)=>BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(at));
    private void Short(int at,short value)=>BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(at),value);
    private string Text(int at)
    {
        var characters=MemoryMarshal.Cast<byte,char>(bytes.AsSpan(at,64));
        int end=characters.IndexOf('\0');
        return new string(end<0?characters:characters[..end]);
    }
    private void Text(int at,string value)
    {
        var characters=MemoryMarshal.Cast<byte,char>(bytes.AsSpan(at,64));
        characters.Clear();value.AsSpan(0,Math.Min(value.Length,31)).CopyTo(characters);
    }
}
