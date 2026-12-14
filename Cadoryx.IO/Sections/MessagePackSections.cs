using System.Collections.Immutable;
using Cadoryx.Db;
using MessagePack;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;

namespace Cadoryx.IO.Sections;

/// <summary>Version 2 uses explicit numeric DTO keys; no typeless or contractless deserialization.</summary>
internal static partial class MessagePackSections
{
    private static readonly MessagePackSerializerOptions Options=MessagePackSerializerOptions.Standard
        .WithSecurity(MessagePackSecurity.UntrustedData.WithMaximumObjectGraphDepth(128))
        .WithCompression(MessagePackCompression.None);

    public static byte[] Encode(string kind,object section)=>kind switch
    {
        "document"=>Serialize(Doc((DocumentSection)section)),
        "structure"=>Serialize(Structure((StructureSection)section)),
        "features"=>Serialize(new PackFeatures(((FeaturesSection)section).Features.Select(F).ToArray())),
        "presentation"=>Serialize(Presentation((PresentationSection)section)),
        _=>throw new NotSupportedException(kind)
    };
    public static T Decode<T>(string kind,ReadOnlyMemory<byte> bytes)
    {
        object result=kind switch
        {
            "document"=>Doc(Read<PackDocument>(bytes)),
            "structure"=>Structure(Read<PackStructure>(bytes)),
            "features"=>new FeaturesSection(Read<PackFeatures>(bytes).Features.Select(F).ToImmutableArray()),
            "presentation"=>Presentation(Read<PackPresentation>(bytes)),
            _=>throw new NotSupportedException(kind)
        };
        return (T)result;
    }
    private static byte[] Serialize<T>(T value)=>MessagePackSerializer.Serialize(value,Options);
    private static T Read<T>(ReadOnlyMemory<byte> bytes) where T:class
    {
        var reader=new MessagePackReader(bytes);
        var result=MessagePackSerializer.Deserialize<T>(ref reader,Options)??throw new CadMessage("IO.NullMessagePackSection","Null MessagePack section.").Corrupt();
        if(!reader.End)throw new CadMessage("IO.TrailingMessagePackSectionData","Trailing MessagePack section data.").Corrupt();
        return result;
    }
    private static PackDocument Doc(DocumentSection d)=>new(d.Id.Value,d.StateId.Value,d.Name,d.RootAssemblyId.Value,
        (int)d.Settings.DisplayUnit,d.Settings.DecimalPlaces,d.Settings.LinearToleranceMm,d.Settings.AngularToleranceRad,
        d.Settings.Grid.Visible,d.Settings.Grid.SpacingMm,d.Settings.Grid.Snap,
        d.Settings.BackgroundTopArgb,d.Settings.BackgroundBottomArgb,
        d.Settings.Origin.Visible,(int)d.Settings.Origin.Style,d.Settings.Origin.SizeMm,
        (int)d.Settings.WorkPlane.Kind,d.Settings.WorkPlane.OffsetMm,
        (d.AssemblyConstraints.IsDefault?[]:d.AssemblyConstraints).OrderBy(c=>c.Id.Value).Select(C).ToArray(),
        d.Settings.WorkPlane.Kind==DocumentWorkPlaneKind.Custom?
            T(new RigidTransform3d(d.Settings.WorkPlane.CustomOrigin,d.Settings.WorkPlane.CustomRotation)):null);
    private static DocumentSection Doc(PackDocument d)
    {
        if(d.WorkPlaneKind==(int)DocumentWorkPlaneKind.Custom&&d.CustomWorkPlane is null ||
           d.WorkPlaneKind!=(int)DocumentWorkPlaneKind.Custom&&d.CustomWorkPlane is not null)
            throw new CadMessage("IO.CustomWorkPlanePayloadNot","Custom work plane payload does not match its kind.").Corrupt();
        var custom=d.CustomWorkPlane is {} transform?T(transform):RigidTransform3d.Identity;
        return new(new(d.Id),new(d.StateId),d.Name,new(d.Root),
        new DocumentSettings((LengthUnit)d.Unit,d.Decimals,d.LinearTolerance,d.AngularTolerance)
        { Grid = new(d.GridVisible,d.GridSpacingMm,d.GridSnap),
          BackgroundTopArgb=d.BackgroundTopArgb, BackgroundBottomArgb=d.BackgroundBottomArgb,
          Origin=new(d.OriginVisible,(DocumentOriginStyle)d.OriginStyle,d.OriginSizeMm),
          WorkPlane=new((DocumentWorkPlaneKind)d.WorkPlaneKind,d.WorkPlaneOffsetMm)
          {CustomOrigin=custom.Translation,CustomRotation=custom.Rotation} },
        (d.AssemblyConstraints??[]).Select(c=>C(c,new DocumentId(d.Id))).ToImmutableArray());
    }
    private static PackAssemblyConstraint C(AssemblyConstraint c)=>new(c.Id.Value,c.Name,(int)c.Kind,
        c.PrimaryPath.Slots.Select(s=>s.Value).ToArray(),c.PrimaryDefinitionId.Value,
        c.SecondaryPath?.Slots.Select(s=>s.Value).ToArray(),c.SecondaryDefinitionId?.Value,
        [c.PrimaryLocalPoint.X,c.PrimaryLocalPoint.Y,c.PrimaryLocalPoint.Z],
        [c.SecondaryLocalPoint.X,c.SecondaryLocalPoint.Y,c.SecondaryLocalPoint.Z],
        c.TargetDistanceMm,c.FixedWorld is {} world?T(world):null,
        c.PrimaryTopology is {} primary?PackTopology(primary):null,
        c.SecondaryTopology is {} secondary?PackTopology(secondary):null,c.IsEnabled,c.SchemaVersion,
        c.PrimaryLocalAxis==Vector3d.Zero?null:[c.PrimaryLocalAxis.X,c.PrimaryLocalAxis.Y,c.PrimaryLocalAxis.Z],
        c.SecondaryLocalAxis==Vector3d.Zero?null:[c.SecondaryLocalAxis.X,c.SecondaryLocalAxis.Y,c.SecondaryLocalAxis.Z],
        c.TargetAngleRad,c.PrimaryDatum is {} first?D(first):null,
        c.SecondaryDatum is {} second?D(second):null,c.OffsetMm,(int)c.Alignment);
    private static PackAssemblyDatum D(AssemblyDatumReference d)=>new(
        d.Path.Slots.Select(s=>s.Value).ToArray(),d.DefinitionId.Value,d.BodyId.Value,
        d.FeatureId?.Value,d.Revision.Value,d.Asset.Sha256,d.Fingerprint,d.FullTopologyIndex,
        (int)d.Geometry,[d.LocalPoint.X,d.LocalPoint.Y,d.LocalPoint.Z],
        [d.LocalAxis.X,d.LocalAxis.Y,d.LocalAxis.Z],d.RadiusMm,d.SchemaVersion,d.HalfAngleRad,d.MinorRadiusMm);
    private static AssemblyDatumReference D(PackAssemblyDatum d,DocumentId document)
    {
        if(d.Slots is null||d.Slots.Length>128||d.Point is not {Length:3}||d.Axis is not {Length:3})
            throw new CadMessage("IO.MalformedAssemblyDatum","Malformed assembly datum.").Corrupt();
        return new(new(document,d.Slots.Select(s=>new ComponentSlotId(s))),new(d.Definition),new(d.Body),
            d.Feature is {} f?new FeatureId(f):null,new(d.Revision),new(d.Asset),d.Fingerprint,d.Index,
            (AssemblyDatumGeometry)d.Geometry,new(d.Point[0],d.Point[1],d.Point[2]),
            new(d.Axis[0],d.Axis[1],d.Axis[2]),d.Radius,d.Version,d.HalfAngle,d.MinorRadius);
    }
    private static AssemblyConstraint C(PackAssemblyConstraint c,DocumentId document)
    {
        if(c.PrimarySlots is null||c.PrimaryPoint is not {Length:3}||c.SecondaryPoint is not {Length:3}||
           c.PrimarySlots.Length>128||c.SecondarySlots?.Length>128||
           c.PrimaryAxis is not null and not {Length:3}||c.SecondaryAxis is not null and not {Length:3})
            throw new CadMessage("IO.MalformedAssemblyConstraintPathPoint","Malformed assembly constraint path or point.").Corrupt();
        return new(new(c.Id),c.Name,
        (AssemblyConstraintKind)c.Kind,new(document,c.PrimarySlots.Select(id=>new ComponentSlotId(id))),new(c.PrimaryDefinition),
        c.SecondarySlots is {} slots?new OccurrencePath(document,slots.Select(id=>new ComponentSlotId(id))):null,
        c.SecondaryDefinition is {} definition?new DefinitionId(definition):null,
        new(c.PrimaryPoint[0],c.PrimaryPoint[1],c.PrimaryPoint[2]),
        new(c.SecondaryPoint[0],c.SecondaryPoint[1],c.SecondaryPoint[2]),c.DistanceMm,
        c.FixedWorld is {} world?T(world):null,
        c.PrimaryTopology is {} primary?UnpackTopology(primary):null,
        c.SecondaryTopology is {} secondary?UnpackTopology(secondary):null,c.Enabled,c.Version,
        c.PrimaryAxis is {} pa?new(pa[0],pa[1],pa[2]):Vector3d.Zero,
        c.SecondaryAxis is {} sa?new(sa[0],sa[1],sa[2]):Vector3d.Zero,c.TargetAngleRad,
        c.PrimaryDatum is {} first?D(first,document):null,
        c.SecondaryDatum is {} second?D(second,document):null,c.OffsetMm,(AssemblyMateAlignment)c.Alignment);
    }
    public static byte[] UpgradeDocumentAssemblyAngles(ReadOnlyMemory<byte> bytes)
    {
        var old=Read<PackDocument>(bytes);
        return Serialize(old with{AssemblyConstraints=old.AssemblyConstraints??[]});
    }
    public static byte[] UpgradeDocumentAssemblyDatums(ReadOnlyMemory<byte> bytes)
    {
        var old=Read<PackDocument>(bytes);
        if((old.AssemblyConstraints??[]).Any(c=>c.PrimaryDatum is not null||c.SecondaryDatum is not null))
            throw new CadMessage("IO.AnalyticDatumsCannotDeclaredLegacy","Analytic datums cannot be declared by a legacy document section.").Corrupt();
        return Serialize(old);
    }
    public static byte[] UpgradeCustomDocumentWorkPlane(ReadOnlyMemory<byte> bytes)
    {
        var old=Read<PackDocument>(bytes);
        if(old.CustomWorkPlane is not null||old.WorkPlaneKind==(int)DocumentWorkPlaneKind.Custom)
            throw new CadMessage("IO.CustomWorkPlaneLegacyDocument","Custom work plane in legacy document schema.").Corrupt();
        return Serialize(old with { CustomWorkPlane=null });
    }
    public static byte[] UpgradeDocumentAssemblyAxes(ReadOnlyMemory<byte> bytes)
    {
        var old=Read<PackDocument>(bytes);
        return Serialize(old with{AssemblyConstraints=old.AssemblyConstraints??[]});
    }
    public static byte[] UpgradeDocumentAssemblyConstraints(ReadOnlyMemory<byte> bytes)
    {
        var old=Read<PackDocument>(bytes);
        return Serialize(old with{AssemblyConstraints=[]});
    }
    public static byte[] UpgradeDocumentWorkPlane(ReadOnlyMemory<byte> bytes)
    {
        var old=Read<PackDocument>(bytes);
        return Serialize(old with { WorkPlaneKind=(int)DocumentWorkPlaneKind.XY, WorkPlaneOffsetMm=0 });
    }
    public static byte[] UpgradeDocumentOrigin(ReadOnlyMemory<byte> bytes)
    {
        var old=Read<PackDocument>(bytes);
        return Serialize(old with { OriginVisible=true, OriginStyle=(int)DocumentOriginStyle.ColorAxes, OriginSizeMm=20 });
    }
    public static byte[] UpgradeDocumentGrid(ReadOnlyMemory<byte> bytes)
    {
        var old=Read<PackDocument>(bytes);
        return Serialize(old with { GridVisible=true, GridSpacingMm=10, GridSnap=false });
    }
    public static byte[] UpgradeDocumentBackground(ReadOnlyMemory<byte> bytes)
    {
        var old=Read<PackDocument>(bytes);
        return Serialize(old with { BackgroundTopArgb=DocumentSettings.DefaultBackgroundTopArgb,
            BackgroundBottomArgb=DocumentSettings.DefaultBackgroundBottomArgb });
    }
    public static byte[] UpgradeSolidDocumentBackground(ReadOnlyMemory<byte> bytes)
    {
        var old=Read<PackDocument>(bytes);
        return Serialize(old with { BackgroundBottomArgb=old.BackgroundTopArgb });
    }
    private static PackStructure Structure(StructureSection s)=>new(s.Definitions.Select(D).ToArray(),s.Bodies.Select(B).ToArray());
    private static StructureSection Structure(PackStructure s)=>new(s.Definitions.Select(D).ToImmutableArray(),s.Bodies.Select(B).ToImmutableArray());
    private static PackDefinition D(CadDefinition d)=>d switch
    {
        AssemblyDefinition a=>new(a.Id.Value,a.Name,true,[],[],a.Children.Select(S).ToArray()),
        PartDefinition p=>new(p.Id.Value,p.Name,false,p.Bodies.Select(x=>x.Value).ToArray(),p.Features.Select(x=>x.Value).ToArray(),[]),
        _=>throw new CadMessage("IO.UnknownDefinition","Unknown definition.").Corrupt()
    };
    private static CadDefinition D(PackDefinition d)
    {
        if(d.Assembly)
        {
            if(d.Bodies.Length>0||d.Features.Length>0)throw new CadMessage("IO.AssemblyCannotOwnPartData","Assembly cannot own part data.").Corrupt();
            return new AssemblyDefinition(new(d.Id),d.Name,d.Children.Select(S).ToImmutableArray());
        }
        if(d.Children.Length>0)throw new CadMessage("IO.PartCannotOwnAssemblySlots","Part cannot own assembly slots.").Corrupt();
        return new PartDefinition(new(d.Id),d.Name,d.Bodies.Select(x=>new BodyId(x)).ToImmutableArray(),d.Features.Select(x=>new FeatureId(x)).ToImmutableArray());
    }
    private static PackSlot S(ComponentSlot s)=>new(s.Id.Value,s.DefinitionId.Value,s.Name,T(s.LocalTransform),s.IsVisible,s.AppearanceOverride is {} a?A(a):null,s.IsSuppressed);
    private static ComponentSlot S(PackSlot s)=>new(new(s.Id),new(s.DefinitionId),s.Name,T(s.Transform),s.Visible,s.Appearance is {} a?A(a):null,s.Suppressed);
    private static PackTransform T(RigidTransform3d t)=>new(t.Translation.X,t.Translation.Y,t.Translation.Z,t.Rotation.X,t.Rotation.Y,t.Rotation.Z,t.Rotation.W);
    private static RigidTransform3d T(PackTransform t)=>new(new(t.X,t.Y,t.Z),new(t.Qx,t.Qy,t.Qz,t.Qw));
    private static PackAppearance A(CadAppearance a)=>new(a.Argb,a.ByLayer,a.PreserveSourceStyles);
    private static CadAppearance A(PackAppearance a)=>new(a.Argb,a.ByLayer,a.PreserveSourceStyles);
    private static PackGeometry G(GeometryAssetRef g)=>new(g.AssetId.Sha256,g.Revision.Value,(int)g.Kind,
        [g.Bounds.Min.X,g.Bounds.Min.Y,g.Bounds.Min.Z],[g.Bounds.Max.X,g.Bounds.Max.Y,g.Bounds.Max.Z],g.VolumeMm3,g.Source?.ContextAssetId.Sha256,g.Source?.DefinitionEntry,
        g.SerializedReferences is {} references?new(references.TableAssetId.Sha256,references.SchemaVersion):null,
        PackViewBounds(g.PresentationBounds));
    private static PackPresentationBounds? PackViewBounds(CadPresentationBounds? value)=>value is null?null:new(
        value.FinitePart is {} min ? [min.Min.X,min.Min.Y,min.Min.Z] : null,
        value.FinitePart is {} max ? [max.Max.X,max.Max.Y,max.Max.Z] : null,value.HasUnboundedExtents);
    private static CadPresentationBounds? UnpackViewBounds(PackPresentationBounds? value)
    {
        if(value is null)return null;
        if((value.Min is null)!=(value.Max is null)||
            (value.Min is not null&&(value.Min.Length!=3||value.Max!.Length!=3)))
            throw new CadMessage("IO.MalformedFinitePresentationBounds","Malformed finite presentation bounds.").Corrupt();
        Bounds3d? finite=null;
        if(value.Min is {} min)
        {
            var max=value.Max!;
            finite=new(new(min[0],min[1],min[2]),new(max[0],max[1],max[2]));
        }
        var result=new CadPresentationBounds(finite,value.HasUnboundedExtents);
        result.Validate();return result;
    }
    private static GeometryAssetRef G(PackGeometry g)
    {
        if(g.Min.Length!=3||g.Max.Length!=3||(g.ContextHash is null)!=(g.Entry is null))throw new CadMessage("IO.MalformedGeometryRecord","Malformed geometry record.").Corrupt();
        return new(new(g.Hash),new(g.Revision),(BodyKind)g.Kind,new(new(g.Min[0],g.Min[1],g.Min[2]),new(g.Max[0],g.Max[1],g.Max[2])),g.Volume,
            g.ContextHash is {} hash?new XdeSourceRef(new(hash),g.Entry!):null,
            SerializedReferences:g.SerializedReferences is {} references?new(new(references.TableHash),references.SchemaVersion):null,
            PresentationBounds:UnpackViewBounds(g.PresentationBounds));
    }
    private static PackBody B(CadBody b)=>new(b.Id.Value,b.PartId.Value,b.Name,G(b.Geometry),b.Producer?.Value,b.LayerId.Value,A(b.Appearance),b.IsVisible,b.MaterialId?.Value);
    private static CadBody B(PackBody b)=>new(new(b.Id),new(b.Part),b.Name,G(b.Geometry),b.Producer is {} producer?new FeatureId(producer):null,new(b.Layer),
        A(b.Appearance),b.Visible,b.Material is {} material?new MaterialId(material):null);
    private static PackFeature F(FeatureDefinition f)=>new(f.Id.Value,f.PartId.Value,f.Name,R(f.Recipe),f.Inputs.Select(x=>x.Value).ToArray(),f.OutputBodyId.Value,G(f.Result),f.SchemaVersion,
        f.OutputMetadata is {} m?new(m.Name,m.Layer.Value,A(m.Appearance),m.Visible,m.Material?.Value):null);
    private static FeatureDefinition F(PackFeature f)=>new(new(f.Id),new(f.Part),f.Name,R(f.Recipe),f.Inputs.Select(x=>new FeatureId(x)).ToImmutableArray(),new(f.Output),G(f.Result),f.Version,
        f.OutputMetadata is {} m?new(m.Name,new(m.Layer),A(m.Appearance),m.Visible,m.Material is {} material?new MaterialId(material):null):null);
    private static SideDraftRecipe ReadSideDraft(PackRecipe r)
    {
        if(r.Numbers.Length!=1&&(r.Numbers.Length<4||r.Numbers.Length%2!=0||r.Numbers[1] is not (0 or 1)))throw new CadMessage("IO.MalformedDraftSteps","Malformed draft steps.").Corrupt();
        return new(G(r.Sources[0]),T(r.Placement!),r.Numbers[0])
        {
            Continuous=r.Numbers.Length>1&&r.Numbers[1]==1,
            Steps=Enumerable.Range(0,r.Numbers.Length<4?0:r.Numbers.Length/2-1).Select(i=>new DraftStep(r.Numbers[2+2*i],r.Numbers[3+2*i])).ToImmutableArray()
        };
    }
    private static PackRecipe R(GeometryRecipe r)
    {
        var packed=RCore(r);
        return r is ExtrudeRecipe e?packed with{SplineKnots=PackKnots(e.Profile.Spline?.Knots),
            SplineHoleKnots=PackHoleKnots(e.Profile.SplineHoles)}:packed;
    }
    private static PackRecipe RCore(GeometryRecipe r)=>r switch
    {
        SweepRecipe sweep=>PackGuided(sweep),
        LoftRecipe loft=>PackGuided(loft),
        ShellRecipe shell=>PackFaceFeatureRecipe(shell),DraftRecipe draft=>PackFaceFeatureRecipe(draft),
        SolidOffsetRecipe offset=>new("solid-offset",[offset.Distance],null,[G(offset.Source)],[],(offset.SharpCorners?1:0)+(offset.Hollow?2:0)),
        SheetMetalRecipe sheet=>PackSheetMetal(sheet),
        SheetMetalConversionRecipe conversion=>PackSheetMetalConversion(conversion),
        SheetMetalSketchedBendRecipe sketchedBend=>PackSheetMetalSketchedBend(sketchedBend),
        SurfaceEditRecipe surface=>new("surface-edit",[surface.Value,surface.Option],null,surface.Inputs.Select(G).ToArray(),[],(int)surface.Operation),
        StructuralMemberRecipe member=>PackStructuralMember(member),
        FilletWeldRecipe weld=>new("fillet-weld",[weld.Leg],null,weld.Inputs.Select(G).ToArray(),[],0),
        Sketch3DRecipe sketch3D=>new("sketch3d",[(int)sketch3D.Curve,sketch3D.BendRadius,sketch3D.Closed?1:0,sketch3D.Points.Length,..sketch3D.Points.SelectMany(p=>new[]{p.X,p.Y,p.Z}),
            ..(sketch3D.Constraints.IsDefaultOrEmpty?Array.Empty<double>():[sketch3D.Constraints.Length,..sketch3D.Constraints.SelectMany(c=>new double[]{(int)c.Kind,c.A,c.B,c.Value})])],null,[],[],0),
        PipeRecipe pipe=>new("pipe",[pipe.OuterDiameter,pipe.Wall],null,[G(pipe.Path)],[],0),
        HelixRecipe or SpringRecipe or FaceFilletRecipe or FullRoundFilletRecipe=>PackPartBasicsRecipe(r),
        ContourLocalRecipe contour=>PackContourRecipe(contour),
        PlanarPushPullRecipe pushPull=>PackFaceEditRecipe(pushPull),DefeatureRecipe defeature=>PackFaceEditRecipe(defeature),FaceOffsetRecipe faceOffset=>PackFaceEditRecipe(faceOffset),
        ExtrudeRecipe {Options:not null} extrusion=>PackAdvancedExtrusion(extrusion),
        LocalFeatureRecipe l=>new("local-box-edge",[l.Box.X,l.Box.Y,l.Box.Z,l.Size,(int)l.First,(int)l.Second,l.SecondDistance??0,l.AdditionalEdges,l.EndRadius??0],T(l.Box.Placement),[G(l.Source)],[],(int)l.Operation),
        HistoryFilletRecipe h=>new("history-edge-fillet",[h.Radius,h.FullTopologyIndex,h.EndRadius??0],null,[G(h.Source)],[],0),
        HistoryChamferRecipe h=>new("history-edge-chamfer",[h.Distance,h.FullTopologyIndex,h.SupportFaceIndex,h.SecondDistance??0],null,[G(h.Source)],[],0),
        BoxRecipe b=>new("box",[b.X,b.Y,b.Z],T(b.Placement),[],[],0),
        CylinderRecipe c=>new("cylinder",[c.Radius,c.Height],T(c.Placement),[],[],0),
        SphereRecipe s=>new("sphere",[s.Radius],T(s.Placement),[],[],0),
        ConeRecipe c=>new("cone",[c.BottomRadius,c.TopRadius,c.Height],T(c.Placement),[],[],0),
        TorusRecipe t=>new("torus",[t.MajorRadius,t.MinorRadius],T(t.Placement),[],[],0),
        WedgeRecipe w=>new("wedge",[w.X,w.Y,w.Z,w.TopX],T(w.Placement),[],[],0),
        ImportedRecipe i=>new("import",[],null,[G(i.Source)],[],0),
        TransformRecipe t=>new("transform",[],T(t.Transform),[G(t.Source)],[],0),
        ScaleRecipe s=>new("scale",[s.Factor,s.Center.X,s.Center.Y,s.Center.Z],null,[G(s.Source)],[],0),
        SplitRecipe s=>new("split",[s.KeepPositive?1:0],T(s.Plane),[G(s.Source)],[],0),
        SideDraftRecipe s=>new("side-draft",s.Steps.IsEmpty?[s.AngleRadians]:[s.AngleRadians,s.Continuous?1:0,..s.Steps.SelectMany(x=>new[]{x.Height,x.AngleRadians})],T(s.NeutralPlane),[G(s.Source)],[],0),
        ThinWallRecipe s=>new("thin-wall",[s.Thickness],T(s.Plane),[G(s.Source)],[],0),
        ThickenRecipe s=>new("thicken",[s.Thickness],null,[G(s.Source)],[],0),
        CurvePatternRecipe or RibRecipe=>PackPathFeature(r),
        HolePatternRecipe p=>PackHolePatternRecipe(p),
        ExtrusionPatternRecipe p=>PackExtrusionPatternRecipe(p),
        FeaturePatternRecipe p=>PackFeaturePatternRecipe(p),
        RepetitionRecipe p=>new("repetition",[],T(p.Frame),[G(p.Source)],[],0,Repetition:
            new((int)p.Kind,p.Count,p.Step,p.CopyIds.ToArray(),(int)p.Output,p.IncludeSource,p.FullCircle,p.Datum,p.DatumRevision,(int)p.StylePolicy)),
        HoleRecipe h=>new("hole",[],T(h.Frame),[G(h.Source)],[],0,Hole:
            new(h.Position.X,h.Position.Y,h.Diameter,h.Through,h.Depth,(int)h.Head,h.HeadDiameter,h.HeadDepth,h.HeadAngle,
                h.Standard?.NominalMm,h.Standard is {} spec?(int)spec.Fit:null,h.Standard is null?null:h.Standard.Catalog??MetricClearanceHoles.Catalog,h.Datum,h.DatumRevision,Thread(h.Thread),
                h.Standard?.Size,HoleSeat(h.Seat),h.SlotLength,h.SlotAngle,
                h.AdditionalPositions.IsDefaultOrEmpty?null:h.AdditionalPositions.Select(p=>new[]{p.X,p.Y}).ToArray())),
        ThreadFeatureRecipe t=>PackThreadFeature(t),
        SheetMetalEdgeFlangeRecipe edgeFlange=>PackSheetMetalEdgeFlange(edgeFlange),
        SheetMetalFormRecipe form=>PackSheetMetalForm(form),
        BooleanRecipe b=>new("boolean",[],null,b.Inputs.Select(G).ToArray(),[],(int)b.Operation),
        ExtrudeRecipe e when e.Profile.Circle is {} c=>new("extrude-circle",[e.Distance,c.Center.X,c.Center.Y,c.Radius],T(e.Placement),[],[],0,H(e.Profile),P(e.Profile),null,MixedHoles(e.Profile),I(e.Profile),SplineHoles:SplineHoles(e.Profile)),
        ExtrudeRecipe e when e.Profile.Arc is {} a=>new("extrude-arc",[e.Distance,a.Start.X,a.Start.Y,a.Middle.X,a.Middle.Y,a.End.X,a.End.Y],T(e.Placement),[],[],0),
        ExtrudeRecipe e when e.Profile.Bezier is {} b=>new("extrude-bezier",[e.Distance,b.Start.X,b.Start.Y,b.Control.X,b.Control.Y,b.End.X,b.End.Y],T(e.Placement),[],[],0),
        ExtrudeRecipe e when e.Profile.Spline is {} s=>new("extrude-spline",[e.Distance],T(e.Placement),[],[],0,
            H(e.Profile),P(e.Profile),null,MixedHoles(e.Profile),I(e.Profile),
            s.Controls.Select(p=>new[]{p.X,p.Y}).ToArray(),SplineHoles(e.Profile)),
        ExtrudeRecipe e when !e.Profile.BoundaryCurves.IsEmpty=>new("extrude-mixed",[e.Distance],T(e.Placement),[],[],0,H(e.Profile),P(e.Profile),
            e.Profile.BoundaryCurves.Select(PackCurve).ToArray(),MixedHoles(e.Profile),I(e.Profile),SplineHoles:SplineHoles(e.Profile)),
        ExtrudeRecipe e=>new("extrude",[e.Distance],T(e.Placement),[],e.Profile.Points.Select(p=>new[]{p.X,p.Y}).ToArray(),0,H(e.Profile),P(e.Profile),null,MixedHoles(e.Profile),I(e.Profile),SplineHoles:SplineHoles(e.Profile)),
        RevolveRecipe v=>RevolvePack(v),
        _=>throw new NotSupportedException("Unknown recipe cannot be persisted.")
    };
    private static GeometryRecipe R(PackRecipe r)
    {
        // 2026-12-10: the conversion payload belongs to its own kind only, whatever other payload a record carries.
        if((r.Kind==SheetMetalConversionKind)!=(r.SheetMetalConversion is not null))throw new CadMessage("IO.InvalidSheetMetalConversionPayloadKind","Invalid conversion to sheet metal payload/kind.").Corrupt();
        if((r.Kind==SketchedBendKind)!=(r.SketchedBend is not null))throw new CadMessage("IO.InvalidSheetMetalSketchedBend","Invalid sketched bend.").Corrupt();
        if(r.SketchedBend is not null)return ReadSheetMetalSketchedBend(r);
        // 2026-12-10: a forming tool (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5) carries its payload, and only it does.
        if((r.Kind=="sheet-metal-form")!=(r.SheetMetalForm is not null))throw new CadMessage("IO.InvalidSheetMetalForm","Invalid forming tool feature.").Corrupt();
        if(r.SheetMetalForm is not null)return ReadSheetMetalForm(r);
        if((r.Kind=="feature-pattern")!=(r.FeaturePattern is not null))throw new CadMessage("IO.InvalidFeaturePatternPayloadKind","Invalid feature pattern payload/kind.").Corrupt();
        if(r.FeaturePattern is not null)return ReadFeaturePatternRecipe(r);
        if((r.Kind==EdgeFlangeKind)!=(r.EdgeFlange is not null))throw InvalidEdgeFlange();
        if(r.EdgeFlange is not null)return ReadSheetMetalEdgeFlange(r);
        if(r.PartBasics is not null&&!PartBasicsFits(r))throw new CadMessage("IO.UnexpectedPartBasicsPayload","Unexpected part basics payload on this recipe kind.").Corrupt();
        if(IsPartBasicsKind(r.Kind))return ReadPartBasics(r);
        if((r.Kind is "planar-push-pull" or "defeature" or "face-offset")!=(r.FaceEdit is not null))throw new CadMessage("IO.InvalidFaceEditPayloadKind","Invalid face-edit payload/kind.").Corrupt();
        if(r.FaceEdit is not null)return ReadFaceEditRecipe(r);
        if((r.Kind=="contour-local")!=(r.ContourLocal is not null))throw new CadMessage("IO.InvalidContourPayloadKind","Invalid contour payload/kind.").Corrupt();
        if(r.ContourLocal is not null)return ReadContourRecipe(r);
        if(r.Kind=="solid-offset")return ReadSolidOffsetRecipe(r);
        if(r.Kind=="surface-edit")return ReadSurfaceEditRecipe(r);
        if(r.Kind=="structural-member")return ReadStructuralMember(r);
        if(r.Kind=="fillet-weld")return ReadFilletWeld(r);
        if(r.Kind=="sketch3d")return ReadSketch3D(r);
        if(r.Kind=="pipe")return ReadPipe(r);
        if(r.Kind=="sheet-metal")return ReadSheetMetalRecipe(r);
        if(r.SheetMetalConversion is not null)return ReadSheetMetalConversion(r);
        if((r.Kind=="thread")!=(r.ThreadFeature is not null))throw new CadMessage("IO.InvalidThreadFeaturePayloadKind","Invalid thread feature payload/kind.").Corrupt();
        if(r.ThreadFeature is not null)return ReadThreadFeature(r);
        if(IsPathFeature(r.Kind))return ReadPathFeature(r);
        if(r.PathSource is not null)throw new CadMessage("IO.UnexpectedSketchPathSelectionRecipe","Unexpected sketch path selection on this recipe kind.").Corrupt();
        if(r.SplineKnots is not null&&r.Kind is not ("extrude-spline" or "revolve-spline"))
            throw new CadMessage("IO.UnexpectedAuthorSplineKnotsRecipe","Unexpected author spline knots on this recipe kind.").Corrupt();
        if(r.SplineHoleKnots is not null&&r.Kind is not ("extrude" or "extrude-circle" or "extrude-mixed" or "extrude-spline" or
            "revolve" or "revolve-circle" or "revolve-mixed" or "revolve-spline"))
            throw new CadMessage("IO.UnexpectedAuthorSplineHoleKnots","Unexpected author spline hole knots on this recipe kind.").Corrupt();
        if(r.SplineKnots is not null&&r.SplineControls is null)
            throw new CadMessage("IO.SplineKnotsWithoutControls","Spline knots without controls.").Corrupt();
        CheckHoleKnots(r.SplineHoles,r.SplineHoleKnots);
        if((r.Kind=="revolve"||r.Kind.StartsWith("revolve-",StringComparison.Ordinal))&&
            (r.Operation is not (0 or 1 or 2)||r.Extrusion is not null||r.Guided is not null||r.FaceFeature is not null))
            throw new CadMessage("IO.RevolutionCannotContainAnotherModeling","Revolution cannot contain another modeling operation's payload.").Corrupt();
        if((r.Kind=="extrusion-pattern")!=(r.ExtrusionPattern is not null))throw new CadMessage("IO.InvalidExtrusionReplayPayloadKind","Invalid extrusion replay payload/kind.").Corrupt();
        if(r.ExtrusionPattern is not null)return ReadExtrusionPatternRecipe(r);
        if((r.Kind=="hole-pattern")!=(r.HolePattern is not null))throw new CadMessage("IO.InvalidHoleReplayPayloadKind","Invalid hole replay payload/kind.").Corrupt();
        if(r.HolePattern is not null)return ReadHolePatternRecipe(r);
        if(r.RevolveAxis is {} axis)
        {
            if(r.Kind is not ("revolve" or "revolve-circle" or "revolve-arc" or "revolve-mixed" or "revolve-bezier" or "revolve-spline"))
                throw new CadMessage("IO.UnexpectedRevolutionAxisPayload","Unexpected revolution axis payload.").Corrupt();
            if(axis.Point is not {Length:3}||axis.Direction is not {Length:3})throw new CadMessage("IO.MalformedRevolutionAxis","Malformed revolution axis.").Corrupt();
            var reference=new RevolveAxisReference(new(axis.Point[0],axis.Point[1],axis.Point[2]),
                new(axis.Direction[0],axis.Direction[1],axis.Direction[2]),axis.Datum,axis.DatumRevision);
            reference.Validate();
            // A custom-axis profile may cross the legacy Z axis. Decode its analytical shape as an extrusion first.
            var profile=(ExtrudeRecipe)R(r with{Kind=r.Kind=="revolve"?"extrude":"extrude-"+r.Kind[8..],RevolveAxis=null,Operation=0,Sources=[],PartBasics=null});
            var revolution=Joined(r,new RevolveRecipe(profile.Profile,profile.Distance,profile.Placement){Axis=reference});
            revolution.Validate();return revolution;
        }
        if((r.Kind is "shell" or "draft")!=(r.FaceFeature is not null))throw new CadMessage("IO.InvalidShellDraftPayloadKind","Invalid shell/draft payload/kind.").Corrupt();
        if(r.FaceFeature is not null)return ReadFaceFeatureRecipe(r);
        if((r.Kind is "sweep" or "loft")!=(r.Guided is not null))throw new CadMessage("IO.InvalidGuidedAuthoringPayloadKind","Invalid guided authoring payload/kind.").Corrupt();
        if(r.Guided is not null)return ReadGuided(r);
        if(r.Extrusion is not null)return ReadAdvancedExtrusion(r);
        if((r.Kind=="repetition")!=(r.Repetition is not null))throw new CadMessage("IO.InvalidRepetitionPayloadKind","Invalid repetition payload/kind.").Corrupt();
        if((r.Kind=="hole")!=(r.Hole is not null))throw new CadMessage("IO.InvalidHolePayloadKind","Invalid hole payload/kind.").Corrupt();
        if(r.Kind is "revolve" or "revolve-circle" or "revolve-arc" or "revolve-mixed" or "revolve-bezier" or "revolve-spline")
        {
            var extrusion=(ExtrudeRecipe)R(r with{Kind=r.Kind=="revolve"?"extrude":"extrude-"+r.Kind[8..],Operation=0,Sources=[],PartBasics=null});
            var revolution=Joined(r,new RevolveRecipe(extrusion.Profile,extrusion.Distance,extrusion.Placement));
            revolution.Validate();return revolution;
        }
        int numbers=r.Kind switch{"scale"=>4,"split"=>1,"side-draft"=>1,"thin-wall"=>1,"thicken"=>1,"local-box-edge"=>9,"history-edge-fillet"=>3,"history-edge-chamfer"=>4,"extrude-circle"=>4,"extrude-arc" or "extrude-bezier"=>7,"cylinder"=>2,"box"=>3,"sphere"=>1,"cone"=>3,"torus"=>2,"wedge"=>4,"extrude" or "extrude-mixed" or "extrude-spline" or "revolve"=>1,_=>0};
        if(r.Numbers.Length!=numbers&&r.Kind!="side-draft")throw new CadMessage("IO.InvalidRecipeParameterCount","Invalid recipe parameter count.").Corrupt();
        bool placed=r.Kind is "split" or "side-draft" or "thin-wall" or "local-box-edge" or "box" or "cylinder" or "sphere" or "cone" or "torus" or "wedge" or "transform" or "repetition" or "hole" or "extrude" or "extrude-circle" or "extrude-arc" or "extrude-bezier" or "extrude-spline" or "extrude-mixed" or "revolve";
        if(placed!=(r.Placement is not null))throw new CadMessage("IO.InvalidRecipePlacement","Invalid recipe placement.").Corrupt();
        if(r.Kind is "scale" or "split" or "side-draft" or "thin-wall" or "thicken" or "local-box-edge" or "history-edge-fillet" or "history-edge-chamfer" or "import" or "transform" or "repetition" or "hole"){if(r.Sources.Length!=1)throw new CadMessage("IO.ExpectedOneSource","Expected one source.").Corrupt();}
        else if(r.Kind!="boolean"&&r.Sources.Length!=0)throw new CadMessage("IO.UnexpectedRecipeSource","Unexpected recipe source.").Corrupt();
        if(r.Kind is not ("extrude" or "revolve")&&r.Profile.Length!=0)throw new CadMessage("IO.UnexpectedRecipeProfile","Unexpected recipe profile.").Corrupt();
        if(r.Holes is not null&&r.Kind is not ("extrude" or "extrude-circle" or "extrude-mixed" or "extrude-spline"))throw new CadMessage("IO.UnexpectedCircularHoles","Unexpected circular holes.").Corrupt();
        if(r.PolygonHoles is not null&&r.Kind is not ("extrude" or "extrude-circle" or "extrude-mixed" or "extrude-spline"))throw new CadMessage("IO.UnexpectedPolygonHoles","Unexpected polygon holes.").Corrupt();
        if(r.MixedCurves is not null&&r.Kind!="extrude-mixed")throw new CadMessage("IO.UnexpectedMixedBoundaryCurves","Unexpected mixed boundary curves.").Corrupt();
        if(r.MixedHoles is not null&&r.Kind is not ("extrude" or "extrude-circle" or "extrude-mixed" or "extrude-spline"))throw new CadMessage("IO.UnexpectedMixedHoles","Unexpected mixed holes.").Corrupt();
        if(r.Islands is not null&&r.Kind is not ("extrude" or "extrude-circle" or "extrude-mixed" or "extrude-spline"))throw new CadMessage("IO.UnexpectedIslands","Unexpected islands.").Corrupt();
        if(r.SplineControls is not null&&r.Kind!="extrude-spline")throw new CadMessage("IO.UnexpectedSplineControls","Unexpected spline controls.").Corrupt();
        if(r.SplineHoles is not null&&r.Kind is not ("extrude" or "extrude-circle" or "extrude-mixed" or "extrude-spline"))throw new CadMessage("IO.UnexpectedSplineHoles","Unexpected spline holes.").Corrupt();
        ImmutableArray<CircularSketchRegion> Holes()=>r.Holes is null?[]:r.Holes.Length<=64?
            r.Holes.Select(h=>new CircularSketchRegion(new(h.X,h.Y),h.Radius)).ToImmutableArray():throw new CadMessage("IO.TooManyCircularHoles","Too many circular holes.").Corrupt();
        ImmutableArray<ImmutableArray<Point2d>> PolygonHoles()=>r.PolygonHoles is null?[]:r.PolygonHoles.Length<=64?
            r.PolygonHoles.Select(h=>h is {Vertices:{Length:>=3 and <=10000}}?
                h.Vertices.Select(p=>p is {Length:2}?new Point2d(p[0],p[1]):throw new CadMessage("IO.MalformedPolygonHolePoint","Malformed polygon hole point.").Corrupt()).ToImmutableArray():
                throw new CadMessage("IO.MalformedPolygonHole","Malformed polygon hole.").Corrupt()).ToImmutableArray():
            throw new CadMessage("IO.TooManyPolygonHoles","Too many polygon holes.").Corrupt();
        SketchProfile Profile()=>new(r.Profile.Select(p=>p.Length==2?new Point2d(p[0],p[1]):throw new CadMessage("IO.MalformedProfilePoint","Malformed profile point.").Corrupt()).ToImmutableArray(),null,Holes(),PolygonHoles())
            {MixedHoles=ReadMixedHoles(r.MixedHoles),SplineHoles=ReadSplineHoles(r.SplineHoles,r.SplineHoleKnots),Islands=ReadIslands(r.Islands)};
        return r.Kind switch
        {
            "local-box-edge"=>Local(r),
            "history-edge-fillet"=>HistoryFillet(r),
            "history-edge-chamfer"=>HistoryChamfer(r),
            "box"=>new BoxRecipe(r.Numbers[0],r.Numbers[1],r.Numbers[2],T(r.Placement!)),
            "cylinder"=>new CylinderRecipe(r.Numbers[0],r.Numbers[1],T(r.Placement!)),
            "sphere"=>new SphereRecipe(r.Numbers[0],T(r.Placement!)),
            "cone"=>new ConeRecipe(r.Numbers[0],r.Numbers[1],r.Numbers[2],T(r.Placement!)),
            "torus"=>new TorusRecipe(r.Numbers[0],r.Numbers[1],T(r.Placement!)),
            "wedge"=>new WedgeRecipe(r.Numbers[0],r.Numbers[1],r.Numbers[2],r.Numbers[3],T(r.Placement!)),
            "import"=>new ImportedRecipe(G(r.Sources[0])),
            "transform"=>new TransformRecipe(G(r.Sources[0]),T(r.Placement!)),
            "scale"=>r.Numbers.Length==4?new ScaleRecipe(G(r.Sources[0]),r.Numbers[0],new(r.Numbers[1],r.Numbers[2],r.Numbers[3])):throw new CadMessage("IO.InvalidScaleFeature","Invalid scale feature.").Corrupt(),
            "split"=>r.Numbers.Length==1&&r.Numbers[0] is 0 or 1?new SplitRecipe(G(r.Sources[0]),T(r.Placement!),r.Numbers[0]==1):throw new CadMessage("IO.InvalidSplitFeature","Invalid split feature.").Corrupt(),
            "side-draft"=>ReadSideDraft(r),
            "thin-wall"=>new ThinWallRecipe(G(r.Sources[0]),T(r.Placement!),r.Numbers[0]),
            "thicken"=>new ThickenRecipe(G(r.Sources[0]),r.Numbers[0]),
            "repetition"=>ReadRepetition(r),
            "hole"=>ReadHole(r),
            "boolean"=>new BooleanRecipe((BooleanOperation)r.Operation,r.Sources.Select(G).ToImmutableArray()),
            "extrude"=>new ExtrudeRecipe(Profile(),r.Numbers[0],T(r.Placement!)),
            "extrude-circle"=>CircularExtrude(r,Holes(),PolygonHoles()),
            "extrude-arc"=>ArcExtrude(r),
            "extrude-bezier"=>BezierExtrude(r),
            "extrude-spline"=>SplineExtrude(r),
            "extrude-mixed"=>MixedExtrude(r),
            "revolve"=>new RevolveRecipe(Profile(),r.Numbers[0],T(r.Placement!)),
            _=>throw new CadMessage("IO.UnsupportedFeatureRecipe","Unsupported feature recipe: "+r.Kind,r.Kind).Unsupported()
        };
    }
    private static RepetitionRecipe ReadRepetition(PackRecipe r)
    {
        var p=r.Repetition!;
        if(p.CopyIds is null||p.CopyIds.Length>256||r.Operation!=0)throw new CadMessage("IO.InvalidRepetitionIdentityPayload","Invalid repetition identity payload.").Corrupt();
        var result=new RepetitionRecipe(G(r.Sources[0]),(RepetitionKind)p.Kind,T(r.Placement!),p.Count,p.Step,
            p.CopyIds.ToImmutableArray(),(RepetitionOutput)p.Output,p.IncludeSource,p.FullCircle,p.Datum,p.DatumRevision,
            (RepetitionStylePolicy)(p.StylePolicy??throw new CadMessage("IO.MissingCurrentRepetitionPresentationPolicy","Missing current repetition presentation policy.").Corrupt()));
        result.Validate();return result;
    }
    private static HoleRecipe ReadHole(PackRecipe r)
    {
        var h=r.Hole!;
        if(r.Operation!=0||(h.NominalMm is null)!=(h.Fit is null)||(h.NominalMm is null)!=(h.Catalog is null)||
            h.Catalog is not null&&h.Catalog!=MetricClearanceHoles.Catalog&&!NewerClearance(h.Catalog)||
            (h.ClearanceSize is not null)!=NewerClearance(h.Catalog))throw new CadMessage("IO.InvalidHoleCatalogPayload","Invalid hole catalog payload.").Corrupt();
        ImmutableArray<Point2d> extra=[];
        if(h.AdditionalPositions is {Length:>0} pts)
        {
            if(pts.Any(p=>p is null||p.Length!=2))throw new CadMessage("IO.InvalidHoleCatalogPayload","Invalid hole catalog payload.").Corrupt();
            extra=[..pts.Select(p=>new Point2d(p[0],p[1]))];
        }
        var result=new HoleRecipe(G(r.Sources[0]),T(r.Placement!),new(h.U,h.V),h.Diameter,h.Through,h.Depth,(HoleHead)h.Head,
            h.HeadDiameter,h.HeadDepth,h.HeadAngle,h.NominalMm is {} nominal?new(nominal,(ClearanceFit)h.Fit!.Value){Catalog=NewerClearance(h.Catalog)?h.Catalog:null,Size=h.ClearanceSize}:null,
            h.Datum,h.DatumRevision,Thread(h.Thread)){Seat=HoleSeat(h.Seat),SlotLength=h.SlotLength,SlotAngle=h.SlotAngle,AdditionalPositions=extra};
        result.Validate();return result;
    }
    private static PackRecipe RevolvePack(RevolveRecipe recipe)
    {
        recipe.Validate();
        var packed=R(new ExtrudeRecipe(recipe.Profile,recipe.AngleRadians,recipe.Placement));
        return packed with{Kind=packed.Kind=="extrude"?"revolve":"revolve-"+packed.Kind[8..],RevolveAxis=PackAxis(recipe.Axis),
            Operation=(int)recipe.Operation,Sources=recipe.Source is {} source?[G(source)]:[],PartBasics=PackRevolveEnds(recipe)};
    }
    // P11 (2026-12-09): a revolution added to or cut from the result of its input carries the operation and that result; the profile is
    // read as before. A file of an earlier version has neither.
    private static RevolveRecipe Joined(PackRecipe r,RevolveRecipe revolution)
    {
        revolution=WithRevolveEnds(r,revolution);
        if(r.Operation==0&&r.Sources.Length==0)return revolution;
        if(r.Operation is not (1 or 2)||r.Sources.Length!=1)throw new CadMessage("IO.InvalidRevolutionOperation","Invalid revolution operation or source.").Corrupt();
        return revolution with{Operation=(ExtrusionOperation)r.Operation,Source=G(r.Sources[0])};
    }
    private static PackRevolveAxis? PackAxis(RevolveAxisReference? axis)=>axis is null?null:
        new([axis.Point.X,axis.Point.Y,axis.Point.Z],[axis.Direction.X,axis.Direction.Y,axis.Direction.Z],axis.Datum,axis.DatumRevision);
    private static ExtrudeRecipe ArcExtrude(PackRecipe r)
    {
        if(r.Operation!=0||r.Holes is not null||r.PolygonHoles is not null)
            throw new CadMessage("IO.ArcSegmentExtrusionCannotContain","Arc segment extrusion cannot contain holes or another operation.").Corrupt();
        var n=r.Numbers;
        var profile=new SketchProfile([]){Arc=new(new(n[1],n[2]),new(n[3],n[4]),new(n[5],n[6]))};
        var recipe=new ExtrudeRecipe(profile,n[0],T(r.Placement!));recipe.Validate();return recipe;
    }
    private static ExtrudeRecipe BezierExtrude(PackRecipe r)
    {
        if(r.Operation!=0||r.Holes is not null||r.PolygonHoles is not null||r.MixedCurves is not null||
            r.MixedHoles is not null||r.Islands is not null)
            throw new CadMessage("IO.BezierSegmentExtrusionCannotContain","Bezier segment extrusion cannot contain holes or another operation.").Corrupt();
        var n=r.Numbers;
        var profile=new SketchProfile([]){Bezier=new(new(n[1],n[2]),new(n[3],n[4]),new(n[5],n[6]))};
        var recipe=new ExtrudeRecipe(profile,n[0],T(r.Placement!));recipe.Validate();return recipe;
    }
    private static ExtrudeRecipe SplineExtrude(PackRecipe r)
    {
        if(r.Operation!=0||r.MixedCurves is not null||r.SplineControls is not {Length:>=4 and <=CubicSplineDefinition.MaximumControls})
            throw new CadMessage("IO.InvalidSplineExtrusion","Invalid spline extrusion.").Corrupt();
        var controls=r.SplineControls.Select(ReadMixedPoint).ToImmutableArray();
        var profile=new SketchProfile([],null,ReadCircularHoles(r.Holes),ReadPolygonHoles(r.PolygonHoles))
            {Spline=new(controls){Knots=ReadKnots(r.SplineKnots)},MixedHoles=ReadMixedHoles(r.MixedHoles),SplineHoles=ReadSplineHoles(r.SplineHoles,r.SplineHoleKnots),Islands=ReadIslands(r.Islands)};
        var recipe=new ExtrudeRecipe(profile,r.Numbers[0],T(r.Placement!));
        recipe.Validate();return recipe;
    }
    private static ExtrudeRecipe MixedExtrude(PackRecipe r)
    {
        if(r.Operation!=0||r.MixedCurves is not {Length:>=1 and <=256})
            throw new CadMessage("IO.InvalidMixedProfileExtrusion","Invalid mixed profile extrusion.").Corrupt();
        var curves=r.MixedCurves.Select(ReadCurve).ToImmutableArray();
        var profile=new SketchProfile([],null,ReadCircularHoles(r.Holes),ReadPolygonHoles(r.PolygonHoles))
            {BoundaryCurves=curves,MixedHoles=ReadMixedHoles(r.MixedHoles),SplineHoles=ReadSplineHoles(r.SplineHoles,r.SplineHoleKnots),Islands=ReadIslands(r.Islands)};
        var recipe=new ExtrudeRecipe(profile,r.Numbers[0],T(r.Placement!));recipe.Validate();return recipe;
    }
    private static PackMixedCurve PackCurve(SketchBoundaryCurve c)=>new([c.Start.X,c.Start.Y],[c.End.X,c.End.Y],
        c.Middle is {} middle?[middle.X,middle.Y]:null,
        c.BezierControl is {} control?[control.X,control.Y]:null,
        c.SplineControls.IsDefaultOrEmpty?null:c.SplineControls.Select(p=>new[]{p.X,p.Y}).ToArray(),PackKnots(c.SplineKnots),PackEllipse(c.Ellipse),PackFreeform(c.Freeform),c.Expression is {} expression?PackExpression(expression):null);
    private static PackMixedCurve[][]? MixedHoles(SketchProfile p)=>p.MixedHoles.IsDefaultOrEmpty?null:
        p.MixedHoles.Select(h=>h.Select(PackCurve).ToArray()).ToArray();
    private static double[][][]? SplineHoles(SketchProfile p)=>p.SplineHoles.IsDefaultOrEmpty?null:
        p.SplineHoles.Select(h=>h.Controls.Select(point=>new[]{point.X,point.Y}).ToArray()).ToArray();
    private static ImmutableArray<CubicSplineRegion> ReadSplineHoles(double[][][]? holes,PackSplineKnots?[]? knots=null)
    {
        CheckHoleKnots(holes,knots);
        return holes is null?[]:holes.Length<=64?holes.Select((h,index)=>h is {Length:>=4 and <=CubicSplineDefinition.MaximumControls}?
            new CubicSplineRegion(h.Select(ReadMixedPoint).ToImmutableArray()){Knots=ReadKnots(knots?[index])}:
            throw new CadMessage("IO.MalformedSplineHole","Malformed spline hole.").Corrupt()).ToImmutableArray():
            throw new CadMessage("IO.TooManySplineHoles","Too many spline holes.").Corrupt();
    }
    private static void CheckHoleKnots(double[][][]? controls,PackSplineKnots?[]? knots)
    {
        if(knots is not null&&(controls is null||controls.Length!=knots.Length))
            throw new CadMessage("IO.SplineHoleKnotTableDiffers","Spline hole knot table differs from its authored controls.").Corrupt();
    }
    private static PackSplineKnots? PackKnots(CubicSplineKnotVector? knots)=>knots is null?null:new(knots.Knots.ToArray(),knots.Multiplicities.ToArray());
    private static CubicSplineKnotVector? ReadKnots(PackSplineKnots? knots)=>knots is null?null:
        knots.Knots is {Length:>=2 and <=CubicSplineDefinition.MaximumControls}&&knots.Multiplicities is not null&&knots.Knots.Length==knots.Multiplicities.Length?
        new(knots.Knots.ToImmutableArray(),knots.Multiplicities.ToImmutableArray()):throw new CadMessage("IO.MalformedCubicKnotVector","Malformed cubic knot vector.").Corrupt();
    private static PackSplineKnots?[]? PackHoleKnots(ImmutableArray<CubicSplineRegion> holes)=>holes.Any(h=>h.Knots is not null)?holes.Select(h=>PackKnots(h.Knots)).ToArray():null;
    private static PackIsland[]? I(SketchProfile p)=>p.Islands.IsDefaultOrEmpty?null:p.Islands.Select(PackIslandRegion).ToArray();
    private static PackIsland PackIslandRegion(SketchIslandRegion i)=>new(
        i.Points.Select(point=>new[]{point.X,point.Y}).ToArray(),
        i.Circle is {} c?new PackCircularHole(c.Center.X,c.Center.Y,c.Radius):null,
        i.BoundaryCurves.IsDefaultOrEmpty?null:i.BoundaryCurves.Select(PackCurve).ToArray(),
        i.Spline is {} spline?spline.Controls.Select(point=>new[]{point.X,point.Y}).ToArray():null,
        i.Holes.IsDefaultOrEmpty?null:i.Holes.Select(h=>new PackCircularHole(h.Center.X,h.Center.Y,h.Radius)).ToArray(),
        i.PolygonHoles.IsDefaultOrEmpty?null:i.PolygonHoles.Select(h=>new PackPolygonHole(h.Select(p=>new[]{p.X,p.Y}).ToArray())).ToArray(),
        i.MixedHoles.IsDefaultOrEmpty?null:i.MixedHoles.Select(h=>h.Select(PackCurve).ToArray()).ToArray(),
        i.SplineHoles.IsDefaultOrEmpty?null:i.SplineHoles.Select(h=>h.Controls.Select(p=>new[]{p.X,p.Y}).ToArray()).ToArray(),
        i.Islands.IsDefaultOrEmpty?null:i.Islands.Select(PackIslandRegion).ToArray(),PackKnots(i.Spline?.Knots),PackHoleKnots(i.SplineHoles));
    private static Point2d ReadMixedPoint(double[]? values)=>values is {Length:2}?new(values[0],values[1]):
        throw new CadMessage("IO.MalformedMixedBoundaryPoint","Malformed mixed boundary point.").Corrupt();
    private static SketchBoundaryCurve ReadCurve(PackMixedCurve? c)=>c is null?throw new CadMessage("IO.NullMixedCurve","Null mixed curve.").Corrupt():
        new(ReadMixedPoint(c.Start),ReadMixedPoint(c.End),c.Middle is null?null:ReadMixedPoint(c.Middle))
        {BezierControl=c.BezierControl is null?null:ReadMixedPoint(c.BezierControl),
         SplineControls=c.SplineControls is null?[]:c.SplineControls.Length<=CubicSplineDefinition.MaximumControls?
            c.SplineControls.Select(ReadMixedPoint).ToImmutableArray():throw new CadMessage("IO.TooManySplineControls","Too many spline controls.").Corrupt(),
         SplineKnots=ReadKnots(c.SplineKnots),Ellipse=ReadEllipse(c.Ellipse),Freeform=ReadFreeform(c.Freeform),Expression=c.Expression is {} expression?ReadExpression(expression):null};
    private static ImmutableArray<ImmutableArray<SketchBoundaryCurve>> ReadMixedHoles(PackMixedCurve[][]? holes)=>holes is null?[]:
        holes.Length<=64?holes.Select(h=>h is {Length:>=1 and <=256}?h.Select(ReadCurve).ToImmutableArray():
            throw new CadMessage("IO.MalformedMixedHole","Malformed mixed hole.").Corrupt()).ToImmutableArray():throw new CadMessage("IO.TooManyMixedHoles","Too many mixed holes.").Corrupt();
    private static ImmutableArray<SketchIslandRegion> ReadIslands(PackIsland[]? islands)
    {
        int count=0;return ReadIslands(islands,0,ref count);
    }
    private static ImmutableArray<SketchIslandRegion> ReadIslands(PackIsland[]? islands,int depth,ref int count)
    {
        if(islands is null)return [];
        if(islands.Length>64||depth>12||count+islands.Length>64)
            throw new CadMessage("IO.TooManyNestedIslands","Too many nested islands.").Corrupt();
        count+=islands.Length;
        var result=ImmutableArray.CreateBuilder<SketchIslandRegion>(islands.Length);
        foreach(var i in islands)
        {
            if(i is null||i.Points is null)throw new CadMessage("IO.MalformedIsland","Malformed island.").Corrupt();
            var points=i.Points.Select(p=>p is {Length:2}?new Point2d(p[0],p[1]):
                throw new CadMessage("IO.MalformedIslandPoint","Malformed island point.").Corrupt()).ToImmutableArray();
            var curves=i.MixedCurves is null?ImmutableArray<SketchBoundaryCurve>.Empty:
                i.MixedCurves.Select(ReadCurve).ToImmutableArray();
            if(i.SplineControls is null&&i.SplineKnots is not null)throw new CadMessage("IO.IslandKnotsWithoutSplineControls","Island knots without spline controls.").Corrupt();
            var spline=i.SplineControls is null?null:new CubicSplineRegion(i.SplineControls.Select(ReadMixedPoint).ToImmutableArray()){Knots=ReadKnots(i.SplineKnots)};
            if((i.Circle is not null?1:0)+(points.IsEmpty?0:1)+(curves.IsEmpty?0:1)+(spline is null?0:1)!=1)
                throw new CadMessage("IO.IslandExactlyOneBoundary","Island must have exactly one boundary.").Corrupt();
            result.Add(new SketchIslandRegion(points,i.Circle is {} c?new(new(c.X,c.Y),c.Radius):null,curves)
            {Spline=spline,Holes=ReadCircularHoles(i.Holes),PolygonHoles=ReadPolygonHoles(i.PolygonHoles),
             MixedHoles=ReadMixedHoles(i.MixedHoles),SplineHoles=ReadSplineHoles(i.SplineHoles,i.SplineHoleKnots),
             Islands=ReadIslands(i.Islands,depth+1,ref count)});
        }
        return result.ToImmutable();
    }
    private static ImmutableArray<CircularSketchRegion> ReadCircularHoles(PackCircularHole[]? holes)=>holes is null?[]:
        holes.Length<=64?holes.Select(h=>new CircularSketchRegion(new(h.X,h.Y),h.Radius)).ToImmutableArray():
            throw new CadMessage("IO.TooManyCircularHoles","Too many circular holes.").Corrupt();
    private static ImmutableArray<ImmutableArray<Point2d>> ReadPolygonHoles(PackPolygonHole[]? holes)=>holes is null?[]:
        holes.Length<=64?holes.Select(h=>h is {Vertices:{Length:>=3 and <=10000}}?
            h.Vertices.Select(p=>p is {Length:2}?new Point2d(p[0],p[1]):throw new CadMessage("IO.MalformedPolygonHolePoint","Malformed polygon hole point.").Corrupt()).ToImmutableArray():
            throw new CadMessage("IO.MalformedPolygonHole","Malformed polygon hole.").Corrupt()).ToImmutableArray():throw new CadMessage("IO.TooManyPolygonHoles","Too many polygon holes.").Corrupt();
    private static PackCircularHole[]? H(SketchProfile profile)=>profile.Holes.IsDefaultOrEmpty?null:
        profile.Holes.Select(h=>new PackCircularHole(h.Center.X,h.Center.Y,h.Radius)).ToArray();
    private static PackPolygonHole[]? P(SketchProfile profile)=>profile.PolygonHoles.IsDefaultOrEmpty?null:
        profile.PolygonHoles.Select(h=>new PackPolygonHole(h.Select(p=>new[]{p.X,p.Y}).ToArray())).ToArray();
    private static ExtrudeRecipe CircularExtrude(PackRecipe r,ImmutableArray<CircularSketchRegion> holes,
        ImmutableArray<ImmutableArray<Point2d>> polygonHoles)
    {
        if(r.Operation!=0)throw new CadMessage("IO.InvalidCircularExtrusionOperation","Invalid circular extrusion operation.").Corrupt();
        var result=new ExtrudeRecipe(SketchProfile.FromCircle(new(r.Numbers[1],r.Numbers[2]),r.Numbers[3]) with
            {Holes=holes,PolygonHoles=polygonHoles,MixedHoles=ReadMixedHoles(r.MixedHoles),SplineHoles=ReadSplineHoles(r.SplineHoles,r.SplineHoleKnots),Islands=ReadIslands(r.Islands)},r.Numbers[0],T(r.Placement!));
        result.Validate();return result;
    }
    private static LocalFeatureRecipe Local(PackRecipe r)
    {
        if(r.Numbers.Skip(4).Take(2).Any(n=>!double.IsFinite(n)||n!=Math.Truncate(n)||n<0||n>5))throw new CadMessage("IO.InvalidSemanticEdgeBoundaries","Invalid semantic edge boundaries.").Corrupt();
        if(!double.IsFinite(r.Numbers[6])||r.Numbers[6]<0||!double.IsFinite(r.Numbers[7])||r.Numbers[7]!=Math.Truncate(r.Numbers[7])||
            r.Numbers[7]<0||r.Numbers[7]>0xfff||!double.IsFinite(r.Numbers[8])||r.Numbers[8]<0)
            throw new CadMessage("IO.InvalidLocalFeatureParameters","Invalid local feature parameters.").Corrupt();
        var second=r.Numbers[6]>0?r.Numbers[6]:(double?)null;
        var end=r.Numbers[8]>0?r.Numbers[8]:(double?)null;
        var result=new LocalFeatureRecipe(G(r.Sources[0]),new(r.Numbers[0],r.Numbers[1],r.Numbers[2],T(r.Placement!)),(BoxBoundary)r.Numbers[4],(BoxBoundary)r.Numbers[5],(LocalFeatureOperation)r.Operation,r.Numbers[3],second,(int)r.Numbers[7],end);result.Validate();return result;
    }
    private static HistoryFilletRecipe HistoryFillet(PackRecipe r)
    {
        if(!double.IsFinite(r.Numbers[1])||r.Numbers[1]!=Math.Truncate(r.Numbers[1])||r.Operation!=0||
            !double.IsFinite(r.Numbers[2])||r.Numbers[2]<0)
            throw new CadMessage("IO.InvalidHistoryFilletLocator","Invalid history fillet locator.").Corrupt();
        var result=new HistoryFilletRecipe(G(r.Sources[0]),checked((int)r.Numbers[1]),r.Numbers[0],r.Numbers[2]>0?r.Numbers[2]:null);result.Validate();return result;
    }
    private static HistoryChamferRecipe HistoryChamfer(PackRecipe r)
    {
        if(r.Operation!=0||r.Numbers.Skip(1).Take(2).Any(n=>!double.IsFinite(n)||n!=Math.Truncate(n)||n<0||n>100000)||
            !double.IsFinite(r.Numbers[3])||r.Numbers[3]<0)
            throw new CadMessage("IO.InvalidHistoryChamferLocator","Invalid history chamfer locator.").Corrupt();
        var result=new HistoryChamferRecipe(G(r.Sources[0]),checked((int)r.Numbers[1]),checked((int)r.Numbers[2]),
            r.Numbers[0],r.Numbers[3]>0?r.Numbers[3]:null);result.Validate();return result;
    }
    private static PackPresentation Presentation(PresentationSection p)=>new(
        p.Layers.Select(l=>new PackLayer(l.Id.Value,l.Name,l.Argb,l.IsVisible,l.IsLocked)).ToArray(),
        p.Materials.Select(m=>new PackMaterial(m.Id.Value,m.Name,m.DensityKgPerMm3)).ToArray());
    private static PresentationSection Presentation(PackPresentation p)=>new(
        p.Layers.Select(l=>new CadLayer(new(l.Id),l.Name,l.Argb,l.Visible,l.Locked)).ToImmutableArray(),
        p.Materials.Select(m=>new CadMaterial(new(m.Id),m.Name,m.Density)).ToImmutableArray());
}
