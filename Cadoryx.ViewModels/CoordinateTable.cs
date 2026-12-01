using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cadoryx.ViewModels;

/// <summary>A point of a path or an outline as a table row; Number is its place in the table, counted from 1.</summary>
public sealed partial class CoordinateRow:ObservableObject
{
    [ObservableProperty] private double x,y,z;
    /// <summary>The bulge of the edge to the next point (sheet-metal outlines): 0 for a straight edge.</summary>
    [ObservableProperty] private double bulge;
    [ObservableProperty] private int number;
}

/// <summary>
/// Keeps a table of points and an editor's text (x,y,z; … or x,y[,b]; …) the same: the table to edit point by point
/// (2026-12-01: paths and outlines could only be typed as one line of numbers), the text as the editor stores, checks and
/// still offers for pasting. A text that does not read leaves the table as it was until it reads again.
/// </summary>
public sealed class CoordinateTable
{
    private readonly ObservableCollection<CoordinateRow> rows;
    private readonly Func<string,IReadOnlyList<CoordinateRow>?> read;
    private readonly Func<IReadOnlyList<CoordinateRow>,string> write;
    private readonly Action<string> setText;
    private bool syncing;

    public CoordinateTable(ObservableCollection<CoordinateRow> rows,Func<string,IReadOnlyList<CoordinateRow>?> read,
        Func<IReadOnlyList<CoordinateRow>,string> write,Action<string> setText)
    {this.rows=rows;this.read=read;this.write=write;this.setText=setText;}

    /// <summary>The text changed: the table shows its points.</summary>
    public void Load(string text)
    {
        if(syncing||read(text) is not {} parsed)return;
        syncing=true;
        try
        {
            foreach(var row in rows)row.PropertyChanged-=OnRowChanged;
            rows.Clear();
            foreach(var row in parsed){row.PropertyChanged+=OnRowChanged;rows.Add(row);}
        }
        finally{syncing=false;}
        Renumber();
    }
    /// <summary>Puts <paramref name="row"/> at <paramref name="index"/> and writes the text.</summary>
    public void Insert(int index,CoordinateRow row)
    {
        row.PropertyChanged+=OnRowChanged;rows.Insert(Math.Clamp(index,0,rows.Count),row);Write();
    }
    public void Remove(CoordinateRow row)
    {
        if(!rows.Remove(row))return;
        row.PropertyChanged-=OnRowChanged;Write();
    }
    /// <summary>Moves <paramref name="row"/> one place up (-1) or down (+1).</summary>
    public void Move(CoordinateRow row,int step)
    {
        int from=rows.IndexOf(row),to=from+step;
        if(from<0||to<0||to>=rows.Count)return;
        rows.Move(from,to);Write();
    }
    private void OnRowChanged(object? sender,PropertyChangedEventArgs e){if(e.PropertyName!=nameof(CoordinateRow.Number))Write();}
    private void Write()
    {
        if(syncing)return;
        syncing=true;
        try{setText(write(rows));}
        finally{syncing=false;}
        Renumber();
    }
    private void Renumber(){for(int i=0;i<rows.Count;i++)rows[i].Number=i+1;}
}
