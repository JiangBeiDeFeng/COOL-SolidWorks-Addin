using System;
using System.Collections.Generic;

namespace COOL_SW_Addin
{
    public class PartItem
    {
        public bool Selected { get; set; }
        public string Name { get; set; }
        public string Category { get; set; }
        public int Quantity { get; set; }
        public string Material { get; set; }
        public string SurfaceFinish { get; set; }
        public double ThicknessMM { get; set; }
        public string BBoxStr { get; set; }
        public string HoleSummary { get; set; }
        public string FeatureSummary { get; set; }
        public string Reason { get; set; }

        public string FilePath { get; set; }
        public string ConfigName { get; set; }
        public string ComponentName { get; set; }
        public bool IsSheetMetal { get; set; }
        public bool IsNativePart { get; set; }
        public bool IsStepSource { get; set; }
        public List<double> HoleWizardDias { get; set; }

        public string ThicknessText
        {
            get
            {
                if (!IsSheetMetal || ThicknessMM <= 0) return "-";
                if (Math.Abs(ThicknessMM - Math.Round(ThicknessMM, 0)) < 0.01)
                    return "T" + ThicknessMM.ToString("0");
                if (Math.Abs(ThicknessMM * 10 - Math.Round(ThicknessMM * 10, 0)) < 0.01)
                    return "T" + ThicknessMM.ToString("0.0");
                return "T" + ThicknessMM.ToString("0.00");
            }
        }

        public PartItem()
        {
            HoleWizardDias = new List<double>();
            Name = "";
            Category = "";
            Material = "待指定材质";
            SurfaceFinish = "";
            BBoxStr = "-";
            HoleSummary = "";
            FeatureSummary = "";
            Reason = "";
            FilePath = "";
            ConfigName = "";
            ComponentName = "";
            Quantity = 1;
        }
    }

    public class ScanResult
    {
        public string SourceName { get; set; }
        public string SourceRootDir { get; set; }
        public bool IsFromAssembly { get; set; }
        public string ActiveDocTitle { get; set; }
        public List<PartItem> Items { get; set; }
        public List<string> VirtualParts { get; set; }

        public ScanResult()
        {
            Items = new List<PartItem>();
            VirtualParts = new List<string>();
            SourceName = "";
            SourceRootDir = "";
            ActiveDocTitle = "";
        }
    }

    public class ExportOptions
    {
        public bool ExportSheetMetalDxf { get; set; }
        public bool DxfIncludeBendLines { get; set; }
        public bool DxfGroupByThickness { get; set; }
        public bool ExportMachinedStep { get; set; }
        public bool ExportSheetMetalStep { get; set; }
        public bool ExportSldDrw { get; set; }
        public bool ExportPdf { get; set; }
        public bool ExportDwg { get; set; }
        public bool OverwriteExistingDrw { get; set; }
        public bool AutoDimGeometry { get; set; }
        public bool InsertNativeHoleCallouts { get; set; }
        public bool AutoOptimizeScale { get; set; }
        public bool AddTechRequirements { get; set; }
        public bool AddHeaderInfoNote { get; set; }
        public bool UseFirstAngle { get; set; }
        public bool ShowHiddenLines { get; set; }
        public bool IsoShowHiddenLines { get; set; }
        public string CustomDrwTemplate { get; set; }
        public string DefaultMaterial { get; set; }
        public string DefaultSurfaceFinish { get; set; }
        public string CustomOutputRoot { get; set; }
        public int MaxHolePosDims { get; set; }
        public int MaxStepEdgeDims { get; set; }

        public ExportOptions()
        {
            ExportSheetMetalDxf = true;
            DxfIncludeBendLines = true;
            DxfGroupByThickness = true;
            ExportMachinedStep = true;
            ExportSheetMetalStep = false;
            ExportSldDrw = true;
            ExportPdf = true;
            ExportDwg = true;
            OverwriteExistingDrw = false;
            AutoDimGeometry = true;
            InsertNativeHoleCallouts = true;
            AutoOptimizeScale = true;
            AddTechRequirements = true;
            AddHeaderInfoNote = true;
            UseFirstAngle = true;
            ShowHiddenLines = true;
            IsoShowHiddenLines = false;
            CustomDrwTemplate = "";
            DefaultMaterial = "";
            DefaultSurfaceFinish = "";
            CustomOutputRoot = "";
            MaxHolePosDims = 10;
            MaxStepEdgeDims = 4;
        }
    }

    public class ExportSummary
    {
        public string OutputRoot { get; set; }
        public string BomCsvPath { get; set; }
        public int OkDxf { get; set; }
        public int FailDxf { get; set; }
        public int OkStep { get; set; }
        public int FailStep { get; set; }
        public int OkDrw { get; set; }
        public int FailDrw { get; set; }
        public int OkPdf { get; set; }
        public int FailPdf { get; set; }
        public int OkDwg { get; set; }
        public int FailDwg { get; set; }
        public int TotalDimsAdded { get; set; }
        public bool WasCancelled { get; set; }
    }
}
