using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace COOL_SW_Addin
{
    public static class DrawingAndExportEngine
    {
        private class ViewFeatureItem
        {
            public object Entity;
            public double Vx;
            public double Vy;
            public double SheetX;
            public double SheetY;
            public double ValueMM;
        }

        private struct Rect2D
        {
            public double X1, Y1, X2, Y2;
            public Rect2D(double x1, double y1, double x2, double y2)
            {
                X1 = x1; Y1 = y1; X2 = x2; Y2 = y2;
            }
        }

        private struct Seg2D
        {
            public double X1, Y1, X2, Y2;
            public Seg2D(double x1, double y1, double x2, double y2)
            {
                X1 = x1; Y1 = y1; X2 = x2; Y2 = y2;
            }
        }

        public static string ResolveDrawingTemplate(ISldWorks swApp, string customTpl)
        {
            string swDefault = "";
            try { swDefault = swApp.GetUserPreferenceStringValue((int)swUserPreferenceStringValue_e.swDefaultTemplateDrawing) ?? ""; } catch { }

            string[] candidates = new string[]
            {
                customTpl ?? "",
                swDefault,
                @"C:\ProgramData\SOLIDWORKS\SOLIDWORKS 2021\templates\gb_a3.drwdot",
                @"C:\ProgramData\SOLIDWORKS\SOLIDWORKS 2021\templates\gb_a4.drwdot",
                @"D:\SolideWroks\SOLIDWORKS\data\templates\gb.drwdot"
            };
            foreach (string c in candidates)
            {
                string p = (c ?? "").Trim();
                if (!string.IsNullOrEmpty(p) && File.Exists(p)) return p;
            }
            return "";
        }

        public static ExportSummary RunBatchExport(
            ISldWorks swApp,
            ScanResult scan,
            List<PartItem> selectedItems,
            ExportOptions opts,
            Func<bool> isCancelRequested,
            Action<int, int, string> onProgress)
        {
            var summary = new ExportSummary();
            if (selectedItems == null || selectedItems.Count == 0)
                throw new InvalidOperationException("请先勾选至少一个需要导出的零件。");

            string drwTpl = "";
            if (opts.ExportSldDrw || opts.ExportPdf || opts.ExportDwg)
            {
                drwTpl = ResolveDrawingTemplate(swApp, opts.CustomDrwTemplate);
                if (string.IsNullOrEmpty(drwTpl))
                    throw new FileNotFoundException("未找到可用的工程图模板（.drwdot），请在界面上指定一个模板文件。");
            }

            string baseRoot = !string.IsNullOrWhiteSpace(opts.CustomOutputRoot) && Directory.Exists(opts.CustomOutputRoot)
                ? opts.CustomOutputRoot.Trim()
                : scan.SourceRootDir;

            string timeTag = DateTime.Now.ToString("yyyyMMdd_HHmm");
            string outRoot = Path.Combine(baseRoot, "COOL_出图_" + ScannerEngine.SanitizeFileName(scan.SourceName) + "_" + timeTag);
            Directory.CreateDirectory(outRoot);
            summary.OutputRoot = outRoot;

            string dirConv = Path.Combine(outRoot, "00_STEP转换零件");
            string dirDxf = Path.Combine(outRoot, "01_钣金下料_DXF");
            string dirStep = Path.Combine(outRoot, "02_机加3D_STEP");
            string dirDrw = Path.Combine(outRoot, "03_工程图_SLDDRW");
            string dirPdf = Path.Combine(outRoot, "04_工程图_PDF");
            string dirDwg = Path.Combine(outRoot, "05_工程图_DWG");

            if (opts.ExportSldDrw) Directory.CreateDirectory(dirDrw);
            if (opts.ExportPdf) Directory.CreateDirectory(dirPdf);
            if (opts.ExportDwg) Directory.CreateDirectory(dirDwg);

            var openBefore = ScannerEngine.SnapshotOpenDocs(swApp);

            // Detect multi-config collision for naming
            var pathCfgCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var it in selectedItems)
            {
                int c;
                pathCfgCount.TryGetValue(it.FilePath, out c);
                pathCfgCount[it.FilePath] = c + 1;
            }

            var bomRows = new List<string[]>();
            int total = selectedItems.Count;

            for (int i = 0; i < total; i++)
            {
                if (isCancelRequested != null && isCancelRequested())
                {
                    summary.WasCancelled = true;
                    break;
                }

                PartItem item = selectedItems[i];
                string safeBase = ScannerEngine.SanitizeFileName(item.Name);
                if (pathCfgCount.ContainsKey(item.FilePath) && pathCfgCount[item.FilePath] > 1 && !string.IsNullOrEmpty(item.ConfigName))
                    safeBase += "_" + ScannerEngine.SanitizeFileName(item.ConfigName);

                string matName = string.IsNullOrWhiteSpace(item.Material)
                    ? (string.IsNullOrWhiteSpace(opts.DefaultMaterial) ? "待指定材质" : opts.DefaultMaterial.Trim())
                    : item.Material.Trim();
                string safeMat = ScannerEngine.SanitizeFileName(matName);

                if (onProgress != null)
                    onProgress(i + 1, total, string.Format("[{0}/{1}] 正在处理：{2} ({3})", i + 1, total, item.Name, item.Category));

                IModelDoc2 workDoc = null;
                string workModelPath = item.FilePath;
                bool openedByUs = false;
                bool isSM = item.IsSheetMetal;
                double thickMM = item.ThicknessMM;
                string bboxStr = item.BBoxStr;

                string tapHint = "";
                int dimCnt = 0;

                try
                {
                    if (item.IsStepSource)
                    {
                        Directory.CreateDirectory(dirConv);
                        int lImpErr = 0, lSaveErr = 0, lSaveWarn = 0;
                        IImportStepData impData = swApp.GetImportFileData(item.FilePath) as IImportStepData;
                        if (impData != null) impData.MapConfigurationData = true;
                        workDoc = swApp.LoadFile4(item.FilePath, "r", impData, ref lImpErr);
                        if (workDoc != null)
                        {
                            openedByUs = true;
                            bool isAsm = (workDoc.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY);
                            workModelPath = Path.Combine(dirConv, safeBase + (isAsm ? ".SLDASM" : ".SLDPRT"));
                            workDoc.Extension.SaveAs(workModelPath, (int)swSaveAsVersion_e.swSaveAsCurrentVersion, (int)swSaveAsOptions_e.swSaveAsOptions_Silent, null, ref lSaveErr, ref lSaveWarn);
                            if (!isAsm)
                            {
                                PartItem refreshed = ScannerEngine.AnalyzeAndClassifyPart(workDoc, workModelPath, "", "", opts.DefaultMaterial, false);
                                bboxStr = refreshed.BBoxStr;
                                item.BBoxStr = bboxStr;
                            }
                            else
                            {
                                bboxStr = GetAssemblyBoxStr(workDoc);
                                item.BBoxStr = bboxStr;
                            }
                        }
                    }
                    else
                    {
                        workDoc = ScannerEngine.AcquirePartDoc(swApp, item.FilePath, openBefore, out openedByUs);
                    }

                    if (workDoc == null || string.IsNullOrEmpty(workModelPath) || !File.Exists(workModelPath))
                    {
                        summary.FailDrw++;
                    }
                    else
                    {
                        bool isPartDoc = (workDoc.GetType() == (int)swDocumentTypes_e.swDocPART);
                        if (isPartDoc)
                            ActivatePartAndConfig(swApp, workDoc, item.ConfigName);

                        // 1. Sheet Metal 1:1 DXF
                        if (isSM && isPartDoc && opts.ExportSheetMetalDxf)
                        {
                            Directory.CreateDirectory(dirDxf);
                            string tStr = thickMM > 0 ? item.ThicknessText : "T未知";
                            string dxfDir = opts.DxfGroupByThickness
                                ? Path.Combine(dirDxf, safeMat + "_" + tStr + "mm")
                                : dirDxf;
                            Directory.CreateDirectory(dxfDir);

                            string dxfPath = Path.Combine(dxfDir, string.Format("{0}_{1}_{2}_x{3}.dxf", safeBase, safeMat, tStr, item.Quantity));
                            if (ExportSheetMetalToDxf((IPartDoc)workDoc, workModelPath, dxfPath, opts.DxfIncludeBendLines))
                                summary.OkDxf++;
                            else
                                summary.FailDxf++;
                        }

                        // 2. Machined (and optional Sheet Metal) 3D STEP
                        if (item.IsNativePart && isPartDoc && ((!isSM && opts.ExportMachinedStep) || (isSM && opts.ExportSheetMetalStep)))
                        {
                            Directory.CreateDirectory(dirStep);
                            string stepPath = Path.Combine(dirStep, string.Format("{0}_{1}_x{2}.STEP", safeBase, safeMat, item.Quantity));
                            if (ExportPartToStep(workDoc, stepPath))
                                summary.OkStep++;
                            else
                                summary.FailStep++;
                        }

                        // 3. Engineering Drawing (.SLDDRW + .PDF + .DWG)
                        if (opts.ExportSldDrw || opts.ExportPdf || opts.ExportDwg)
                        {
                            string qtySuffix = item.Quantity > 1 ? "_x" + item.Quantity : "";
                            string outDrwFile = Path.Combine(dirDrw, safeBase + ".SLDDRW");
                            string outPdfFile = Path.Combine(dirPdf, safeBase + qtySuffix + ".pdf");
                            string outDwgFile = Path.Combine(dirDwg, safeBase + qtySuffix + ".dwg");

                            string effFinish = !string.IsNullOrWhiteSpace(item.SurfaceFinish)
                                ? item.SurfaceFinish.Trim()
                                : (opts.DefaultSurfaceFinish ?? "").Trim();
                            string headerNote = BuildHeaderNote(item.Name, bboxStr, matName, effFinish, item.Quantity, isSM, thickMM);

                            int drwRes, pdfRes, dwgRes;
                            ProcessDrawingForPart(
                                swApp, openBefore, workModelPath, item.ConfigName, isSM, item.IsNativePart,
                                item.HoleWizardDias, item.HoleSummary, drwTpl, headerNote, effFinish, opts,
                                outDrwFile, outPdfFile, outDwgFile,
                                out drwRes, out pdfRes, out dwgRes, out dimCnt, out tapHint);

                            summary.TotalDimsAdded += dimCnt;

                            if (drwRes == 1 || drwRes == 2) summary.OkDrw++;
                            else summary.FailDrw++;

                            if (opts.ExportPdf)
                            {
                                if (pdfRes == 1) summary.OkPdf++;
                                else summary.FailPdf++;
                            }
                            if (opts.ExportDwg)
                            {
                                if (dwgRes == 1) summary.OkDwg++;
                                else summary.FailDwg++;
                            }
                        }
                    }
                }
                catch
                {
                    summary.FailDrw++;
                }
                finally
                {
                    if (openedByUs && workDoc != null)
                    {
                        try { swApp.CloseDoc(workDoc.GetTitle()); } catch { }
                    }
                }

                string bomFinish = !string.IsNullOrWhiteSpace(item.SurfaceFinish)
                    ? item.SurfaceFinish.Trim()
                    : (opts.DefaultSurfaceFinish ?? "").Trim();
                string bomMat = (string.IsNullOrWhiteSpace(matName) || matName == "待指定材质") ? "" : matName.Trim();
                string bomProc = isSM ? "钣金件" : "机加件";
                string bomThick = (isSM && thickMM > 0) ? item.ThicknessText : "";
                string bomBox = (bboxStr == "-" || bboxStr == "(导出时计算)") ? "" : bboxStr;

                bomRows.Add(new string[]
                {
                    (i + 1).ToString(),
                    item.Name,
                    bomProc,
                    item.Quantity.ToString(),
                    bomMat,
                    bomFinish,
                    bomThick,
                    bomBox,
                    ""
                });
            }

            // Write clean factory-ready BOM CSV (direct quote/order sheet for machining/sheet-metal supplier)
            string bomPath = Path.Combine(outRoot, "加工件清单_发加工厂.csv");
            WriteExportBomCsv(bomPath, bomRows);
            summary.BomCsvPath = bomPath;

            // Restore user's original active assembly
            if (!string.IsNullOrEmpty(scan.ActiveDocTitle))
            {
                try
                {
                    int actErr = 0;
                    swApp.ActivateDoc3(scan.ActiveDocTitle, false, 0, ref actErr);
                }
                catch { }
            }

            return summary;
        }

        private static void ProcessDrawingForPart(
            ISldWorks swApp,
            HashSet<string> openBefore,
            string partPath,
            string cfgName,
            bool isSM,
            bool isNativePart,
            List<double> hwDias,
            string hwSummary,
            string drwTpl,
            string headerNote,
            string surfaceFinish,
            ExportOptions opts,
            string outDrwFile,
            string outPdfFile,
            string outDwgFile,
            out int drwRes,
            out int pdfRes,
            out int dwgRes,
            out int totalDims,
            out string tapHintOut)
        {
            drwRes = -1; pdfRes = 0; dwgRes = 0; totalDims = 0; tapHintOut = "";
            IModelDoc2 drawModel = null;
            bool closeAfter = true;

            try
            {
                int lErr = 0, lWarn = 0;
                string siblingDrw = Path.Combine(Path.GetDirectoryName(partPath), Path.GetFileNameWithoutExtension(partPath) + ".SLDDRW");

                IDrawingDoc drawDoc;
                if (!opts.OverwriteExistingDrw && File.Exists(siblingDrw))
                {
                    drawModel = swApp.GetOpenDocumentByName(siblingDrw) as IModelDoc2;
                    if (drawModel == null)
                    {
                        drawModel = swApp.OpenDoc6(siblingDrw, (int)swDocumentTypes_e.swDocDRAWING, (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref lErr, ref lWarn);
                        closeAfter = !openBefore.Contains(siblingDrw);
                    }
                    else
                    {
                        closeAfter = false;
                    }
                    if (drawModel == null) return;
                    drawDoc = (IDrawingDoc)drawModel;
                    swApp.ActivateDoc3(drawModel.GetTitle(), false, 0, ref lErr);
                    try { drawModel.ForceRebuild3(false); } catch { }
                    drwRes = 2;
                }
                else
                {
                    drawModel = swApp.NewDocument(drwTpl, 0, 0, 0) as IModelDoc2;
                    if (drawModel == null) return;
                    drawDoc = (IDrawingDoc)drawModel;
                    ApplyCleanGbDrawingPreferences(drawModel);

                    ISheet sheet1 = drawDoc.GetCurrentSheet() as ISheet;
                    string sheet1Name = sheet1 != null ? sheet1.GetName() : "";
                    double sW = 0, sH = 0;
                    if (sheet1 != null) sheet1.GetSize(ref sW, ref sH);
                    if (sW <= 0) sW = 0.42;
                    if (sH <= 0) sH = 0.297;

                    // 1. Standard 3 orthographic views
                    if (opts.UseFirstAngle)
                        drawDoc.Create1stAngleViews2(partPath);
                    else
                        drawDoc.Create3rdAngleViews2(partPath);

                    // 2. Optimize Sheet 1 scale & GB margins
                    if (opts.AutoOptimizeScale && sheet1 != null)
                        OptimizeSheet1ScaleAndLayout(drawDoc, sheet1, sW, sH);

                    // Snapshot pure-geometry view outlines BEFORE any native callouts or dimensions expand view borders!
                    var pureGeoOutlines = SnapshotOrthoViewOutlines(drawDoc);

                    // 3. Native Hole Wizard callouts + GB cosmetic threads
                    if (isNativePart && opts.InsertNativeHoleCallouts)
                    {
                        try { drawDoc.InsertModelAnnotations3(0, 1048576 + 1, true, true, false, true); } catch { }
                    }

                    // 4. 2D Geometry Auto-Dimensioning Engine (while Hidden Lines Removed so only front-visible edges are measured!)
                    var tapSet = new HashSet<string>();
                    if (opts.AutoDimGeometry)
                    {
                        totalDims += AutoDimOrthoViewsOnSheet(swApp, drawDoc, drawModel, sW, sH, pureGeoOutlines, hwDias, tapSet, opts);
                    }
                    tapHintOut = "";

                    // 4B. Switch ortho views to Hidden Lines Visible (透视内部结构) AFTER auto-dimensioning
                    if (opts.ShowHiddenLines)
                    {
                        ApplyHiddenLinesVisibleToOrthoViews(drawDoc);
                    }

                    // 5. 3D Isometric View on top-right (true Shaded With Edges = swSHADED_EDGES(7), or Hidden Lines Visible if requested)
                    IView isoView = CreateIsoViewSafe(drawDoc, partPath, sW * 0.83, sH * 0.58);
                    if (isoView != null)
                    {
                        try
                        {
                            int isoMode = opts.IsoShowHiddenLines
                                ? (int)swDisplayMode_e.swHIDDEN_GREYED
                                : (int)swDisplayMode_e.swSHADED_EDGES;
                            isoView.SetDisplayMode4(false, isoMode, false, true, true);
                            FitIsoViewNicely(isoView, sW, sH);
                        }
                        catch { }
                    }

                    // 6. Header Note (clear of GB top-left box)
                    if (opts.AddHeaderInfoNote && !string.IsNullOrEmpty(headerNote))
                    {
                        try
                        {
                            double noteX = sW >= 0.38 ? 0.118 : 0.036;
                            drawDoc.CreateText2(headerNote, noteX, sH - 0.017, 0.0, 0.0033, 0.0);
                        }
                        catch { }
                    }

                    // 7. GB Technical Requirements Note above Title Block
                    if (opts.AddTechRequirements)
                        AddTechRequirementsNote(drawDoc, sW, sH, surfaceFinish, hwSummary, tapHintOut);

                    // 8. Sheet Metal Sheet 2 (Flat Pattern + Bend Notes + Unfolded Overall Dims)
                    if (isSM && sheet1 != null)
                    {
                        totalDims += AddSheetMetalFlatSheet(swApp, drawDoc, drawModel, sheet1, partPath, cfgName, sW, sH, opts);
                        try { drawDoc.ActivateSheet(sheet1Name); } catch { }
                    }

                    try
                    {
                        drawModel.ClearSelection2(true);
                        drawModel.ForceRebuild3(false);
                        drawModel.ViewZoomtofit2();
                    }
                    catch { }

                    if (opts.ExportSldDrw)
                    {
                        bool bSave = drawModel.Extension.SaveAs(outDrwFile, (int)swSaveAsVersion_e.swSaveAsCurrentVersion, (int)swSaveAsOptions_e.swSaveAsOptions_Silent, null, ref lErr, ref lWarn);
                        drwRes = (bSave && File.Exists(outDrwFile)) ? 1 : -1;
                    }
                    else
                    {
                        drwRes = 1;
                    }
                }

                // Export PDF (all sheets, suppress viewer popup)
                if (opts.ExportPdf)
                {
                    IExportPdfData pdfData = swApp.GetExportFileData((int)swExportDataFileType_e.swExportPdfData) as IExportPdfData;
                    if (pdfData != null)
                    {
                        pdfData.ViewPdfAfterSaving = false;
                        object sheetNames = drawDoc.GetSheetNames();
                        pdfData.SetSheets((int)swExportDataSheetsToExport_e.swExportData_ExportAllSheets, sheetNames);
                    }
                    bool bPdf = drawModel.Extension.SaveAs(outPdfFile, (int)swSaveAsVersion_e.swSaveAsCurrentVersion, (int)swSaveAsOptions_e.swSaveAsOptions_Silent, pdfData, ref lErr, ref lWarn);
                    pdfRes = (bPdf && File.Exists(outPdfFile)) ? 1 : -1;
                }

                // Export DWG
                if (opts.ExportDwg)
                {
                    bool bDwg = drawModel.Extension.SaveAs(outDwgFile, (int)swSaveAsVersion_e.swSaveAsCurrentVersion, (int)swSaveAsOptions_e.swSaveAsOptions_Silent, null, ref lErr, ref lWarn);
                    dwgRes = (bDwg && File.Exists(outDwgFile)) ? 1 : -1;
                }
            }
            finally
            {
                if (closeAfter && drawModel != null)
                {
                    try { swApp.CloseDoc(drawModel.GetTitle()); } catch { }
                }
            }
        }

        private static void OptimizeSheet1ScaleAndLayout(IDrawingDoc drawDoc, ISheet sheet1, double sW, double sH)
        {
            try
            {
                var views = new List<IView>();
                IView v = drawDoc.GetFirstView() as IView;
                if (v == null) return;
                v = v.GetNextView() as IView; // skip sheet
                while (v != null && views.Count < 3)
                {
                    views.Add(v);
                    v = v.GetNextView() as IView;
                }
                if (views.Count == 0) return;

                double[] props = sheet1.GetProperties2() as double[];
                if (props == null || props.Length < 4 || props[2] <= 0 || props[3] <= 0) return;
                double curScale = props[2] / props[3];

                double[] fOut = views[0].GetOutline() as double[];
                if (fOut == null || fOut.Length < 4) return;
                double fw = fOut[2] - fOut[0], fh = fOut[3] - fOut[1];
                if (fw <= 0 || fh <= 0) return;
                double fCx = (fOut[0] + fOut[2]) / 2.0, fCy = (fOut[1] + fOut[3]) / 2.0;

                int idxBelow = -1, idxRight = -1;
                double bw = 0, bh = 0, rw = 0, rh = 0;

                for (int i = 1; i < views.Count; i++)
                {
                    double[] o = views[i].GetOutline() as double[];
                    if (o == null || o.Length < 4) continue;
                    double ocx = (o[0] + o[2]) / 2.0, ocy = (o[1] + o[3]) / 2.0;
                    if (Math.Abs(ocx - fCx) < Math.Abs(ocy - fCy))
                    {
                        idxBelow = i; bw = o[2] - o[0]; bh = o[3] - o[1];
                    }
                    else
                    {
                        idxRight = i; rw = o[2] - o[0]; rh = o[3] - o[1];
                    }
                }

                double rawW = Math.Max(fw - 0.004, 0.005) + (idxRight >= 0 ? Math.Max(rw - 0.004, 0.005) : 0);
                double rawH = Math.Max(fh - 0.004, 0.005) + (idxBelow >= 0 ? Math.Max(bh - 0.004, 0.005) : 0);
                double boost = Math.Min((sW * 0.56) / rawW, (sH * 0.54) / rawH);

                double newNum, newDen;
                PickStandardScale(curScale * boost, out newNum, out newDen);
                double newScale = newNum / newDen;

                if (newScale > curScale * 1.15 || newScale < curScale * 0.85)
                    sheet1.SetScale(newNum, newDen, false, false);

                fOut = views[0].GetOutline() as double[];
                fw = fOut[2] - fOut[0]; fh = fOut[3] - fOut[1];
                if (idxBelow >= 0) { double[] o = views[idxBelow].GetOutline() as double[]; bw = o[2] - o[0]; bh = o[3] - o[1]; }
                if (idxRight >= 0) { double[] o = views[idxRight].GetOutline() as double[]; rw = o[2] - o[0]; rh = o[3] - o[1]; }

                double leftMargin = 0.076, topMargin = 0.052, gapX = 0.044, gapY = 0.036;
                double needH = fh + bh + (idxBelow >= 0 ? gapY : 0);
                if (sH - topMargin - needH < 0.055) { topMargin = 0.044; gapY = 0.028; }

                double needW = fw + rw + (idxRight >= 0 ? gapX : 0);
                if (leftMargin + needW > sW * 0.72) { leftMargin = 0.064; gapX = 0.032; }

                double[] p1 = new double[] { leftMargin + fw / 2.0, sH - topMargin - fh / 2.0 };
                views[0].Position = p1;

                if (idxBelow >= 0)
                {
                    double y2 = p1[1] - fh / 2.0 - gapY - bh / 2.0;
                    if (y2 - bh / 2.0 < 0.052) y2 = 0.052 + bh / 2.0;
                    views[idxBelow].Position = new double[] { p1[0], y2 };
                }
                if (idxRight >= 0)
                {
                    views[idxRight].Position = new double[] { p1[0] + fw / 2.0 + gapX + rw / 2.0, p1[1] };
                }
            }
            catch { }
        }

        private static Dictionary<string, Rect2D> SnapshotOrthoViewOutlines(IDrawingDoc drawDoc)
        {
            var dict = new Dictionary<string, Rect2D>(StringComparer.OrdinalIgnoreCase);
            try
            {
                IView v = drawDoc.GetFirstView() as IView;
                if (v == null) return dict;
                v = v.GetNextView() as IView;
                while (v != null)
                {
                    double[] o = v.GetOutline() as double[];
                    if (o != null && o.Length >= 4)
                    {
                        // Trim SolidWorks' standard ~2mm outline border slightly for tighter geometry fit
                        dict[v.Name ?? ""] = new Rect2D(o[0], o[1], o[2], o[3]);
                    }
                    v = v.GetNextView() as IView;
                }
            }
            catch { }
            return dict;
        }

        private static void ApplyHiddenLinesVisibleToOrthoViews(IDrawingDoc drawDoc)
        {
            try
            {
                IView v = drawDoc.GetFirstView() as IView;
                if (v == null) return;
                v = v.GetNextView() as IView;
                while (v != null)
                {
                    try
                    {
                        // swDisplayMode_e.swHIDDEN_GREYED (1) = 隐藏线可见 (虚线透视内部结构)
                        v.SetDisplayMode4(false, (int)swDisplayMode_e.swHIDDEN_GREYED, false, true, true);
                    }
                    catch
                    {
                        try { v.SetDisplayMode3(false, (int)swDisplayMode_e.swHIDDEN_GREYED, false, true); } catch { }
                    }
                    v = v.GetNextView() as IView;
                }
            }
            catch { }
        }

        private static int AutoDimOrthoViewsOnSheet(
            ISldWorks swApp, IDrawingDoc drawDoc, IModelDoc2 drawModel,
            double sW, double sH, Dictionary<string, Rect2D> pureGeoOutlines,
            List<double> hwDias, HashSet<string> tapSet, ExportOptions opts)
        {
            int count = 0;
            try
            {
                var orthoViews = new List<IView>();
                var viewRects = new List<Rect2D>();
                IView v = drawDoc.GetFirstView() as IView;
                if (v == null) return 0;
                v = v.GetNextView() as IView;

                while (v != null)
                {
                    Rect2D rect;
                    string vn = v.Name ?? "";
                    if (pureGeoOutlines != null && pureGeoOutlines.TryGetValue(vn, out rect))
                    {
                        orthoViews.Add(v);
                        viewRects.Add(rect);
                    }
                    else
                    {
                        double[] o = v.GetOutline() as double[];
                        if (o != null && o.Length >= 4)
                        {
                            orthoViews.Add(v);
                            viewRects.Add(new Rect2D(o[0], o[1], o[2], o[3]));
                        }
                    }
                    v = v.GetNextView() as IView;
                }

                double frontW = -1, frontH = -1, frontCx = 0, frontCy = 0;
                var sheetOuterDimsPlaced = new HashSet<string>();

                for (int i = 0; i < orthoViews.Count; i++)
                {
                    IView curV = orthoViews[i];
                    Rect2D curR = viewRects[i];
                    double curW = curR.X2 - curR.X1, curH = curR.Y2 - curR.Y1;
                    double curCx = (curR.X1 + curR.X2) / 2.0, curCy = (curR.Y1 + curR.Y2) / 2.0;

                    bool doOverallX, doOverallY, placeHBelow;
                    if (i == 0)
                    {
                        frontW = curW; frontH = curH; frontCx = curCx; frontCy = curCy;
                        doOverallX = true; doOverallY = true; placeHBelow = false;
                    }
                    else if (Math.Abs(curCx - frontCx) < Math.Abs(curCy - frontCy))
                    {
                        doOverallX = Math.Abs(curW - frontW) > 0.002;
                        doOverallY = true;
                        placeHBelow = true; // Top view below Front: horizontal dims go BELOW
                    }
                    else
                    {
                        // Side view to the right of Front: skip redundant overall X if axisymmetric identical profile (e.g. disc Ø48x8)
                        bool identicalToFront = (Math.Abs(curW - frontW) <= 0.002 && Math.Abs(curH - frontH) <= 0.002);
                        doOverallX = !identicalToFront;
                        doOverallY = Math.Abs(curH - frontH) > 0.002;
                        placeHBelow = false;
                    }

                    var otherRects = new List<Rect2D>();
                    for (int j = 0; j < viewRects.Count; j++)
                    {
                        if (j != i) otherRects.Add(viewRects[j]);
                    }

                    count += AutoDimSingleView(swApp, drawDoc, drawModel, curV, sW, sH, curR, doOverallX, doOverallY, placeHBelow, otherRects, sheetOuterDimsPlaced, hwDias, tapSet, opts);
                }
            }
            catch { }
            return count;
        }

        private static int AutoDimSingleView(
            ISldWorks swApp, IDrawingDoc drawDoc, IModelDoc2 drawModel, IView view,
            double sW, double sH, Rect2D pureGeoRect, bool doOverallX, bool doOverallY, bool placeHBelow,
            List<Rect2D> otherViewRects, HashSet<string> sheetOuterDimsPlaced,
            List<double> hwDias, HashSet<string> tapSet, ExportOptions opts)
        {
            int dimAdded = 0;
            try
            {
                drawDoc.ActivateView(view.Name);
                double ox1 = pureGeoRect.X1, oy1 = pureGeoRect.Y1, ox2 = pureGeoRect.X2, oy2 = pureGeoRect.Y2;
                if ((ox2 - ox1) < 0.001 && (oy2 - oy1) < 0.001)
                {
                    double[] vOut = view.GetOutline() as double[];
                    if (vOut == null || vOut.Length < 4) return 0;
                    ox1 = vOut[0]; oy1 = vOut[1]; ox2 = vOut[2]; oy2 = vOut[3];
                    if ((ox2 - ox1) < 0.001 && (oy2 - oy1) < 0.001) return 0;
                }

                try { view.AutoInsertCenterMarks(5, 0, true, true, true, 0.0025, true, true, 0.0); } catch { }

                IMathTransform viewXf = view.ModelToViewTransform;
                IMathUtility math = swApp.GetMathUtility() as IMathUtility;
                if (viewXf == null || math == null) return 0;

                double xfScale = 1.0;
                try
                {
                    double[] arr = viewXf.ArrayData as double[];
                    if (arr != null && arr.Length >= 13 && arr[12] > 0) xfScale = arr[12];
                }
                catch { }

                object[] comps = view.GetVisibleComponents() as object[];
                if (comps == null || comps.Length == 0) return 0;

                double minX = 1e30, maxX = -1e30, minY = 1e30, maxY = -1e30;
                object entLeft = null, entRight = null, entBottom = null, entTop = null;
                int prioLeft = 0, prioRight = 0, prioBottom = 0, prioTop = 0;
                var faceOnCircles = new HashSet<object>();

                var holeList = new List<ViewFeatureItem>();
                var holeSeen = new HashSet<string>();
                var arcSlotList = new List<ViewFeatureItem>();
                var arcSeen = new HashSet<string>();
                var vLineEdges = new List<ViewFeatureItem>();
                var hLineEdges = new List<ViewFeatureItem>();

                foreach (object co in comps)
                {
                    Component2 comp = co as Component2;
                    if (comp == null) continue;
                    IMathTransform compXf = null;
                    try { compXf = comp.Transform2; } catch { }

                    // A) Edges
                    object[] edges = view.GetVisibleEntities2(comp, (int)swViewEntityType_e.swViewEntityType_Edge) as object[];
                    if (edges != null)
                    {
                        foreach (object eo in edges)
                        {
                            IEdge edge = eo as IEdge;
                            if (edge == null) continue;
                            ICurve curve = null;
                            try { curve = edge.GetCurve() as ICurve; } catch { }
                            if (curve == null) continue;

                            if (curve.IsCircle())
                            {
                                double[] cp = curve.CircleParams as double[];
                                if (cp != null && cp.Length >= 7)
                                {
                                    double rad = cp[6];
                                    double diaMM = rad * 2000.0;
                                    double ax2, ay2, az2, cVx, cVy, cSx, cSy;
                                    TransformVec3D(math, compXf, viewXf, cp[3], cp[4], cp[5], out ax2, out ay2, out az2);
                                    TransformPt2DWithSheet(math, compXf, viewXf, xfScale, cp[0], cp[1], cp[2], out cVx, out cVy, out cSx, out cSy);

                                    if (Math.Abs(az2) > 0.92)
                                    {
                                        if (IsFullCircleEdge(edge))
                                        {
                                            faceOnCircles.Add(edge);
                                            ConsiderBound(edge, cVx - rad, ref minX, ref maxX, ref entLeft, ref entRight, ref prioLeft, ref prioRight, 1);
                                            ConsiderBound(edge, cVx + rad, ref minX, ref maxX, ref entLeft, ref entRight, ref prioLeft, ref prioRight, 1);
                                            ConsiderBound(edge, cVy - rad, ref minY, ref maxY, ref entBottom, ref entTop, ref prioBottom, ref prioTop, 1);
                                            ConsiderBound(edge, cVy + rad, ref minY, ref maxY, ref entBottom, ref entTop, ref prioBottom, ref prioTop, 1);

                                            if (diaMM >= 1.0)
                                            {
                                                string hk = string.Format("{0:0}|{1:0}|{2:0.0}", Math.Round(cVx * 1000.0), Math.Round(cVy * 1000.0), Math.Round(diaMM, 1));
                                                if (holeSeen.Add(hk))
                                                    holeList.Add(new ViewFeatureItem { Entity = edge, Vx = cVx, Vy = cVy, ValueMM = diaMM });
                                            }
                                        }
                                        else
                                        {
                                            double radMM = rad * 1000.0;
                                            if (radMM >= 5.0 && GetEdgeArcSweep(edge) >= 2.0)
                                            {
                                                string ak = string.Format("{0:0}|{1:0}|{2:0.0}", Math.Round(cVx * 1000.0), Math.Round(cVy * 1000.0), Math.Round(radMM, 1));
                                                if (arcSeen.Add(ak))
                                                    arcSlotList.Add(new ViewFeatureItem { Entity = edge, Vx = cVx, Vy = cVy, ValueMM = radMM });
                                            }
                                        }
                                    }
                                    else if (Math.Abs(az2) < 0.15)
                                    {
                                        // Edge-on circular end face of disc/cylinder -> thickness & diameter (NOT face-on circle!)
                                        if (Math.Abs(ay2) > 0.90)
                                        {
                                            ConsiderBound(edge, cVy, ref minY, ref maxY, ref entBottom, ref entTop, ref prioBottom, ref prioTop, 3);
                                            ConsiderBound(edge, cVx - rad, ref minX, ref maxX, ref entLeft, ref entRight, ref prioLeft, ref prioRight, 1);
                                            ConsiderBound(edge, cVx + rad, ref minX, ref maxX, ref entLeft, ref entRight, ref prioLeft, ref prioRight, 1);
                                        }
                                        else if (Math.Abs(ax2) > 0.90)
                                        {
                                            ConsiderBound(edge, cVx, ref minX, ref maxX, ref entLeft, ref entRight, ref prioLeft, ref prioRight, 3);
                                            ConsiderBound(edge, cVy - rad, ref minY, ref maxY, ref entBottom, ref entTop, ref prioBottom, ref prioTop, 1);
                                            ConsiderBound(edge, cVy + rad, ref minY, ref maxY, ref entBottom, ref entTop, ref prioBottom, ref prioTop, 1);
                                        }
                                    }
                                }
                            }
                            else if (curve.IsLine())
                            {
                                IVertex vS = edge.GetStartVertex() as IVertex;
                                IVertex vE = edge.GetEndVertex() as IVertex;
                                if (vS != null && vE != null)
                                {
                                    double[] pS = vS.GetPoint() as double[];
                                    double[] pE = vE.GetPoint() as double[];
                                    if (pS != null && pE != null)
                                    {
                                        double x1, y1, x2, y2, sx1, sy1, sx2, sy2;
                                        TransformPt2DWithSheet(math, compXf, viewXf, xfScale, pS[0], pS[1], pS[2], out x1, out y1, out sx1, out sy1);
                                        TransformPt2DWithSheet(math, compXf, viewXf, xfScale, pE[0], pE[1], pE[2], out x2, out y2, out sx2, out sy2);

                                        double sx = Math.Abs(x2 - x1), sy = Math.Abs(y2 - y1);
                                        if (sx < 0.00025 && sy > 0.0005)
                                        {
                                            double avgX = (x1 + x2) / 2.0;
                                            ConsiderBound(edge, avgX, ref minX, ref maxX, ref entLeft, ref entRight, ref prioLeft, ref prioRight, 3);
                                            vLineEdges.Add(new ViewFeatureItem { Entity = edge, Vx = avgX, Vy = sy });
                                        }
                                        if (sy < 0.00025 && sx > 0.0005)
                                        {
                                            double avgY = (y1 + y2) / 2.0;
                                            ConsiderBound(edge, avgY, ref minY, ref maxY, ref entBottom, ref entTop, ref prioBottom, ref prioTop, 3);
                                            hLineEdges.Add(new ViewFeatureItem { Entity = edge, Vx = avgY, Vy = sx });
                                        }
                                    }
                                }
                            }
                        }
                    }

                    // B) Silhouette Edges
                    object[] sils = view.GetVisibleEntities2(comp, (int)swViewEntityType_e.swViewEntityType_SilhouetteEdge) as object[];
                    if (sils != null)
                    {
                        foreach (object so in sils)
                        {
                            ISilhouetteEdge sil = so as ISilhouetteEdge;
                            if (sil == null) continue;
                            IMathPoint mp1 = null, mp2 = null;
                            try { mp1 = sil.GetStartPoint(); mp2 = sil.GetEndPoint(); } catch { }
                            if (mp1 != null && mp2 != null)
                            {
                                double[] sp1 = mp1.ArrayData as double[];
                                double[] sp2 = mp2.ArrayData as double[];
                                if (sp1 != null && sp2 != null)
                                {
                                    double sx1, sy1, sx2, sy2, shX1, shY1, shX2, shY2;
                                    TransformPt2DWithSheet(math, compXf, viewXf, xfScale, sp1[0], sp1[1], sp1[2], out sx1, out sy1, out shX1, out shY1);
                                    TransformPt2DWithSheet(math, compXf, viewXf, xfScale, sp2[0], sp2[1], sp2[2], out sx2, out sy2, out shX2, out shY2);
                                    if (Math.Abs(sx2 - sx1) < 0.00025 && Math.Abs(sy2 - sy1) > 0.0005)
                                    {
                                        ConsiderBound(sil, (sx1 + sx2) / 2.0, ref minX, ref maxX, ref entLeft, ref entRight, ref prioLeft, ref prioRight, 2);
                                        ConsiderBound(sil, sy1, ref minY, ref maxY, ref entBottom, ref entTop, ref prioBottom, ref prioTop, 1);
                                        ConsiderBound(sil, sy2, ref minY, ref maxY, ref entBottom, ref entTop, ref prioBottom, ref prioTop, 1);
                                    }
                                    if (Math.Abs(sy2 - sy1) < 0.00025 && Math.Abs(sx2 - sx1) > 0.0005)
                                    {
                                        ConsiderBound(sil, (sy1 + sy2) / 2.0, ref minY, ref maxY, ref entBottom, ref entTop, ref prioBottom, ref prioTop, 2);
                                        ConsiderBound(sil, sx1, ref minX, ref maxX, ref entLeft, ref entRight, ref prioLeft, ref prioRight, 1);
                                        ConsiderBound(sil, sx2, ref minX, ref maxX, ref entLeft, ref entRight, ref prioLeft, ref prioRight, 1);
                                    }
                                }
                            }
                        }
                    }

                    // C) Vertices fallback
                    object[] verts = view.GetVisibleEntities2(comp, (int)swViewEntityType_e.swViewEntityType_Vertex) as object[];
                    if (verts != null)
                    {
                        foreach (object vo in verts)
                        {
                            IVertex vtx = vo as IVertex;
                            if (vtx == null) continue;
                            double[] vp = vtx.GetPoint() as double[];
                            if (vp != null && vp.Length >= 3)
                            {
                                double vx, vy, shX, shY;
                                TransformPt2DWithSheet(math, compXf, viewXf, xfScale, vp[0], vp[1], vp[2], out vx, out vy, out shX, out shY);
                                ConsiderBound(vtx, vx, ref minX, ref maxX, ref entLeft, ref entRight, ref prioLeft, ref prioRight, 1);
                                ConsiderBound(vtx, vy, ref minY, ref maxY, ref entBottom, ref entTop, ref prioBottom, ref prioTop, 1);
                            }
                        }
                    }
                }

                if (maxX <= minX || maxY <= minY) return 0;

                double viewSpanX = maxX - minX, viewSpanY = maxY - minY;
                double geoMinX = ox1, geoMaxX = ox2, geoMinY = oy1, geoMaxY = oy2;
                double geoW = Math.Max(0.001, geoMaxX - geoMinX);
                double geoH = Math.Max(0.001, geoMaxY - geoMinY);

                // Map every feature's normalized position directly into the pure-geometry sheet bounding box (100% scale & origin invariant!)
                foreach (var f in holeList)
                {
                    f.SheetX = geoMinX + ((f.Vx - minX) / viewSpanX) * geoW;
                    f.SheetY = geoMinY + ((f.Vy - minY) / viewSpanY) * geoH;
                }
                foreach (var f in arcSlotList)
                {
                    f.SheetX = geoMinX + ((f.Vx - minX) / viewSpanX) * geoW;
                    f.SheetY = geoMinY + ((f.Vy - minY) / viewSpanY) * geoH;
                }

                ISelectionMgr selMgr = (ISelectionMgr)drawModel.SelectionManager;
                SelectData selData = selMgr.CreateSelectData();
                selData.View = (SolidWorks.Interop.sldworks.View)view;

                double maxOuterDiaMM = Math.Min(viewSpanX, viewSpanY) * 1000.0;
                // Only treat as circular-centerline datum if the extreme entity is a FACE-ON circle (NOT an edge-on flat disc face!)
                bool leftIsCircle = (entLeft != null && faceOnCircles.Contains(entLeft));
                bool bottomIsCircle = (entBottom != null && faceOnCircles.Contains(entBottom));
                double viewCx = (minX + maxX) / 2.0, viewCy = (minY + maxY) / 2.0;

                var placedH = new HashSet<string>();
                var placedV = new HashSet<string>();
                var placedCalloutBoxes = new List<Rect2D>();
                var placedLeaders = new List<Seg2D>();
                var usedAnchors = new List<double[]>();

                // Collect existing native Hole Wizard callouts on this view (we will relocate any that collide with linear dims!)
                var nativeCalloutDias = new List<double>();
                var nativeCalloutDims = new List<IDisplayDimension>();
                int nativeCalloutCnt = CollectNativeHoleCalloutsOnView(view, nativeCalloutDias, nativeCalloutDims);
                dimAdded += nativeCalloutCnt;

                // Group holes & semicircular slots
                var trueHoles = new List<ViewFeatureItem>();
                var diaGroups = new Dictionary<string, List<ViewFeatureItem>>();
                foreach (var h in holeList)
                {
                    bool isOuterCyl = (Math.Abs(h.ValueMM - maxOuterDiaMM) < 0.8) && (Math.Abs(viewSpanX - viewSpanY) * 1000.0 < 0.8);
                    string outerKey = Math.Round(h.ValueMM, 1).ToString("0.0");

                    // Skip redundant outer cylinder Ø on circular view if another view already dimensioned that exact Ø (e.g. Ø48 on side view)
                    if (isOuterCyl && sheetOuterDimsPlaced != null && sheetOuterDimsPlaced.Contains(outerKey))
                        continue;

                    string dk = h.ValueMM.ToString("0.00");
                    if (!diaGroups.ContainsKey(dk)) diaGroups[dk] = new List<ViewFeatureItem>();
                    diaGroups[dk].Add(h);
                    if (!isOuterCyl)
                    {
                        trueHoles.Add(h);
                    }
                }

                var arcGroups = new Dictionary<string, List<ViewFeatureItem>>();
                foreach (var a in arcSlotList)
                {
                    string ak = a.ValueMM.ToString("0.00");
                    if (!arcGroups.ContainsKey(ak)) arcGroups[ak] = new List<ViewFeatureItem>();
                    arcGroups[ak].Add(a);
                    trueHoles.Add(new ViewFeatureItem { Entity = a.Entity, Vx = a.Vx, Vy = a.Vy, SheetX = a.SheetX, SheetY = a.SheetY, ValueMM = a.ValueMM * 2.0 });
                }

                // =========================================================================
                // STEP 1: Linear Baseline Dimensions FIRST (clean evenly spaced tiers on pure geometry bounds)
                // =========================================================================
                int hTier = 0, vTier = 0;
                double hOffset0 = 0.0095, hStep = 0.0080;
                double vOffset0 = 0.0095;

                int estVCount = doOverallY && !bottomIsCircle ? 1 : 0;
                List<ViewFeatureItem> uniqX = null, uniqY = null, stepX = null, stepY = null;
                if (trueHoles.Count > 0)
                {
                    uniqX = CollectSortedUniqueCoords(trueHoles, true, minX + 0.0005, maxX - 0.0005, 0.0003);
                    uniqY = CollectSortedUniqueCoords(trueHoles, false, minY + 0.0005, maxY - 0.0005, 0.0003);
                    if (entBottom != null && uniqY.Count > 0 && uniqY.Count <= opts.MaxHolePosDims)
                        estVCount += uniqY.Count;
                }
                else
                {
                    stepX = CollectSortedUniqueCoords(vLineEdges, true, minX + 0.0015, maxX - 0.0015, 0.0005);
                    stepY = CollectSortedUniqueCoords(hLineEdges, true, minY + 0.0015, maxY - 0.0015, 0.0005);
                    if (entBottom != null && stepY.Count > 0 && stepY.Count <= opts.MaxStepEdgeDims)
                        estVCount += stepY.Count;
                }
                double availLeftSpan = Math.Max(0.012, geoMinX - 0.035 - vOffset0);
                double vStep = estVCount > 1 ? Clamp(availLeftSpan / (estVCount - 1), 0.0068, 0.0092) : 0.0090;

                if (trueHoles.Count > 0)
                {
                    if (entLeft != null && uniqX != null && uniqX.Count > 0 && uniqX.Count <= opts.MaxHolePosDims)
                    {
                        foreach (var hx in uniqX)
                        {
                            if (leftIsCircle && Math.Abs(hx.Vx - viewCx) < 0.0003) continue;
                            drawModel.ClearSelection2(true);
                            if (SelectViewEntity(entLeft, false, selData) && SelectViewEntity(hx.Entity, true, selData))
                            {
                                double frac = (hx.Vx - minX) / viewSpanX;
                                double tx = Clamp(geoMinX + geoW * (leftIsCircle ? frac : frac * 0.5), 0.036, sW - 0.025);
                                double ty = placeHBelow
                                    ? Clamp(geoMinY - hOffset0 - hTier * hStep, 0.015, sH - 0.022)
                                    : Clamp(geoMaxY + hOffset0 + hTier * hStep, 0.015, sH - 0.022);

                                IDisplayDimension dd = null;
                                try { dd = drawModel.AddHorizontalDimension2(tx, ty, 0.0) as IDisplayDimension; } catch { }
                                string side = (leftIsCircle && hx.Vx < viewCx) ? "L" : "R";
                                if (KeepValidUniqueDim(drawModel, dd, placedH, side, viewSpanX * 1000.0, false))
                                {
                                    try { dd.CenterText = true; } catch { }
                                    dimAdded++; hTier++;
                                }
                            }
                        }
                    }

                    if (entBottom != null && uniqY != null && uniqY.Count > 0 && uniqY.Count <= opts.MaxHolePosDims)
                    {
                        foreach (var hy in uniqY)
                        {
                            if (bottomIsCircle && Math.Abs(hy.Vy - viewCy) < 0.0003) continue;
                            drawModel.ClearSelection2(true);
                            if (SelectViewEntity(entBottom, false, selData) && SelectViewEntity(hy.Entity, true, selData))
                            {
                                double frac = (hy.Vy - minY) / viewSpanY;
                                double vx = Clamp(geoMinX - vOffset0 - vTier * vStep, 0.034, sW - 0.025);
                                double vy = Clamp(geoMinY + geoH * (bottomIsCircle ? frac : frac * 0.5), 0.02, sH - 0.022);

                                IDisplayDimension dd = null;
                                try { dd = drawModel.AddVerticalDimension2(vx, vy, 0.0) as IDisplayDimension; } catch { }
                                string side = (bottomIsCircle && hy.Vy < viewCy) ? "B" : "T";
                                if (KeepValidUniqueDim(drawModel, dd, placedV, side, viewSpanY * 1000.0, false))
                                {
                                    try { dd.CenterText = true; } catch { }
                                    dimAdded++; vTier++;
                                }
                            }
                        }
                    }
                }
                else
                {
                    if (entLeft != null && stepX != null && stepX.Count > 0 && stepX.Count <= opts.MaxStepEdgeDims)
                    {
                        foreach (var sx in stepX)
                        {
                            drawModel.ClearSelection2(true);
                            if (SelectViewEntity(entLeft, false, selData) && SelectViewEntity(sx.Entity, true, selData))
                            {
                                double tx = Clamp(geoMinX + geoW * 0.35, 0.036, sW - 0.025);
                                double ty = placeHBelow
                                    ? Clamp(geoMinY - hOffset0 - hTier * hStep, 0.015, sH - 0.022)
                                    : Clamp(geoMaxY + hOffset0 + hTier * hStep, 0.015, sH - 0.022);
                                IDisplayDimension dd = null;
                                try { dd = drawModel.AddHorizontalDimension2(tx, ty, 0.0) as IDisplayDimension; } catch { }
                                if (KeepValidUniqueDim(drawModel, dd, placedH, "R", viewSpanX * 1000.0, true))
                                {
                                    try { dd.CenterText = true; } catch { }
                                    dimAdded++; hTier++;
                                }
                            }
                        }
                    }

                    if (entBottom != null && stepY != null && stepY.Count > 0 && stepY.Count <= opts.MaxStepEdgeDims)
                    {
                        foreach (var sy in stepY)
                        {
                            drawModel.ClearSelection2(true);
                            if (SelectViewEntity(entBottom, false, selData) && SelectViewEntity(sy.Entity, true, selData))
                            {
                                double vx = Clamp(geoMinX - vOffset0 - vTier * vStep, 0.034, sW - 0.025);
                                double vy = Clamp(geoMinY + geoH * 0.35, 0.02, sH - 0.022);
                                IDisplayDimension dd = null;
                                try { dd = drawModel.AddVerticalDimension2(vx, vy, 0.0) as IDisplayDimension; } catch { }
                                if (KeepValidUniqueDim(drawModel, dd, placedV, "T", viewSpanY * 1000.0, true))
                                {
                                    try { dd.CenterText = true; } catch { }
                                    dimAdded++; vTier++;
                                }
                            }
                        }
                    }
                }

                // Overall Horizontal Dimension (outermost tier)
                if (doOverallX && !leftIsCircle && entLeft != null && entRight != null && viewSpanX > 0.0005)
                {
                    drawModel.ClearSelection2(true);
                    if (SelectViewEntity(entLeft, false, selData) && SelectViewEntity(entRight, true, selData))
                    {
                        double ox = Clamp((geoMinX + geoMaxX) / 2.0, 0.036, sW - 0.025);
                        double oy = placeHBelow
                            ? Clamp(geoMinY - hOffset0 - hTier * hStep - 0.001, 0.015, sH - 0.022)
                            : Clamp(geoMaxY + hOffset0 + hTier * hStep + 0.001, 0.015, sH - 0.022);
                        IDisplayDimension dd = null;
                        try { dd = drawModel.AddHorizontalDimension2(ox, oy, 0.0) as IDisplayDimension; } catch { }
                        if (KeepValidUniqueDim(drawModel, dd, placedH, "R", viewSpanX * 1000.0, false))
                        {
                            try { dd.CenterText = true; } catch { }
                            if (sheetOuterDimsPlaced != null)
                                sheetOuterDimsPlaced.Add(Math.Round(viewSpanX * 1000.0, 1).ToString("0.0"));
                            dimAdded++; hTier++;
                        }
                    }
                }

                // Overall Vertical Dimension (outermost left tier, strictly >= 34mm)
                if (doOverallY && !bottomIsCircle && entBottom != null && entTop != null && viewSpanY > 0.0005)
                {
                    drawModel.ClearSelection2(true);
                    if (SelectViewEntity(entBottom, false, selData) && SelectViewEntity(entTop, true, selData))
                    {
                        double vx = Clamp(geoMinX - vOffset0 - vTier * vStep, 0.034, sW - 0.025);
                        double vy = Clamp((geoMinY + geoMaxY) / 2.0, 0.02, sH - 0.022);
                        IDisplayDimension dd = null;
                        try { dd = drawModel.AddVerticalDimension2(vx, vy, 0.0) as IDisplayDimension; } catch { }
                        if (KeepValidUniqueDim(drawModel, dd, placedV, "T", viewSpanY * 1000.0, false))
                        {
                            try { dd.CenterText = true; } catch { }
                            if (sheetOuterDimsPlaced != null)
                                sheetOuterDimsPlaced.Add(Math.Round(viewSpanY * 1000.0, 1).ToString("0.0"));
                            dimAdded++; vTier++;
                        }
                    }
                }

                // Exact occupied linear-dimension bands
                bool usedTop = (hTier > 0 && !placeHBelow);
                bool usedBot = (hTier > 0 && placeHBelow);
                bool usedLeft = (vTier > 0);
                double topOuterY = usedTop ? (geoMaxY + hOffset0 + (hTier - 1) * hStep + 0.0055) : geoMaxY;
                double botOuterY = usedBot ? (geoMinY - hOffset0 - (hTier - 1) * hStep - 0.0055) : geoMinY;
                double leftOuterX = usedLeft ? Math.Max(0.034, geoMinX - vOffset0 - (vTier - 1) * vStep - 0.0055) : geoMinX;
                Rect2D geoRect = new Rect2D(geoMinX, geoMinY, geoMaxX, geoMaxY);

                var linearBands = new List<Rect2D>();
                if (usedTop) linearBands.Add(new Rect2D(geoMinX - 0.014, geoMaxY - 0.001, geoMaxX + 0.014, topOuterY + 0.003));
                if (usedBot) linearBands.Add(new Rect2D(geoMinX - 0.014, botOuterY - 0.003, geoMaxX + 0.014, geoMinY + 0.001));
                if (usedLeft) linearBands.Add(new Rect2D(leftOuterX - 0.004, geoMinY - 0.008, geoMinX + 0.001, geoMaxY + 0.008));

                // =========================================================================
                // STEP 1B: Relocate ANY native Hole Wizard callout that collides with linear dimensions!
                // (Fixes Image 2 & Image 3: 4 x M5-6H / 2 x M4-6H crashing into top linear dims 7/23/30 & 13/37/50!)
                // =========================================================================
                RelocateCollidingNativeHoleCallouts(
                    nativeCalloutDims, sW, sH, geoRect,
                    usedTop, usedBot, usedLeft, topOuterY, botOuterY, leftOuterX,
                    linearBands, otherViewRects, placedCalloutBoxes, placedLeaders);

                // =========================================================================
                // STEP 2: Smart Nearest-Clean-Side Non-Crossing Hole/Radius Callouts (100% Horizontal GB Bent Leader!)
                // =========================================================================
                int calloutIdx = 0;

                var sortedDiaGroups = diaGroups.Values.OrderByDescending(g => g[0].ValueMM).ToList();
                foreach (var grp in sortedDiaGroups)
                {
                    if (calloutIdx >= 6) break;
                    double diaMM = grp[0].ValueMM;
                    if (nativeCalloutCnt > 0 && IsDiaCoveredByHoleWizard(diaMM, nativeCalloutDias, hwDias))
                        continue;

                    if (PlaceSmartTidyCallout(
                        drawModel, selData, grp, true, sW, sH, geoRect,
                        usedTop, usedBot, usedLeft, topOuterY, botOuterY, leftOuterX,
                        linearBands, otherViewRects, placedCalloutBoxes, placedLeaders, usedAnchors))
                    {
                        dimAdded++;
                        calloutIdx++;
                    }
                }

                // Semicircular Slot Radius Callouts (N-R)
                var sortedArcGroups = arcGroups.Values.OrderByDescending(g => g[0].ValueMM).ToList();
                foreach (var grp in sortedArcGroups)
                {
                    if (calloutIdx >= 9) break;
                    if (PlaceSmartTidyCallout(
                        drawModel, selData, grp, false, sW, sH, geoRect,
                        usedTop, usedBot, usedLeft, topOuterY, botOuterY, leftOuterX,
                        linearBands, otherViewRects, placedCalloutBoxes, placedLeaders, usedAnchors))
                    {
                        dimAdded++;
                        calloutIdx++;
                    }
                }

                drawModel.ClearSelection2(true);
            }
            catch { }
            return dimAdded;
        }

        private static int AddSheetMetalFlatSheet(
            ISldWorks swApp, IDrawingDoc drawDoc, IModelDoc2 drawModel, ISheet sheet1,
            string partPath, string cfgName, double sW, double sH, ExportOptions opts)
        {
            try
            {
                double[] props = sheet1.GetProperties2() as double[];
                string tplFmt = sheet1.GetTemplateName() ?? "";
                int paperSize = (props != null && props.Length >= 7) ? (int)props[0] : (int)swDwgPaperSizes_e.swDwgPaperA3size;
                int tplIn = (props != null && props.Length >= 7) ? (int)props[1] : (int)swDwgTemplates_e.swDwgTemplateNone;
                bool firstAng = (props != null && props.Length >= 7) ? ((int)props[4] != 0) : opts.UseFirstAngle;
                double w = (props != null && props.Length >= 7) ? props[5] : sW;
                double h = (props != null && props.Length >= 7) ? props[6] : sH;
                if (string.IsNullOrEmpty(tplFmt)) tplIn = (int)swDwgTemplates_e.swDwgTemplateNone;

                if (!drawDoc.NewSheet3("展开图", paperSize, tplIn, 1.0, 1.0, firstAng, tplFmt, w, h, "")) return 0;

                ISheet sheet2 = drawDoc.GetCurrentSheet() as ISheet;
                IView flatView = drawDoc.CreateFlatPatternViewFromModelView3(partPath, cfgName ?? "", sW * 0.48, sH * 0.54, 0.0, false, false);
                if (flatView == null)
                    flatView = drawDoc.CreateFlatPatternViewFromModelView3(partPath, "", sW * 0.48, sH * 0.54, 0.0, false, false);
                if (flatView == null) return 0;

                double[] vOut = flatView.GetOutline() as double[];
                if (vOut != null && vOut.Length >= 4)
                {
                    double vw = vOut[2] - vOut[0], vh = vOut[3] - vOut[1];
                    if (vw > 0 && vh > 0 && sheet2 != null)
                    {
                        double rawScale = Math.Min((sW * 0.58) / vw, (sH * 0.52) / vh);
                        double n, d;
                        PickStandardScale(rawScale, out n, out d);
                        sheet2.SetScale(n, d, false, false);
                    }
                }

                flatView.Position = new double[] { sW * 0.48, sH * 0.53 };
                flatView.ShowSheetMetalBendNotes = true;

                if (opts.AutoDimGeometry)
                {
                    double[] fo = flatView.GetOutline() as double[];
                    Rect2D flatRect = (fo != null && fo.Length >= 4) ? new Rect2D(fo[0], fo[1], fo[2], fo[3]) : new Rect2D(0, 0, 0, 0);
                    return AutoDimSingleView(swApp, drawDoc, drawModel, flatView, sW, sH, flatRect, true, true, false, null, null, null, null, opts);
                }
            }
            catch { }
            return 0;
        }

        private static bool ExportSheetMetalToDxf(IPartDoc partDoc, string partPath, string dxfPath, bool includeBendLines)
        {
            try
            {
                double[] alignment = new double[12];
                int smOpts = 1 + (includeBendLines ? 4 : 0);
                bool ok = partDoc.ExportToDWG2(dxfPath, partPath, (int)swExportToDWG_e.swExportToDWG_ExportSheetMetal, true, alignment, false, false, smOpts, null);
                return ok && File.Exists(dxfPath);
            }
            catch
            {
                return false;
            }
        }

        private static bool ExportPartToStep(IModelDoc2 partDoc, string stepPath)
        {
            try
            {
                int lErr = 0, lWarn = 0;
                bool ok = partDoc.Extension.SaveAs(stepPath, (int)swSaveAsVersion_e.swSaveAsCurrentVersion, (int)swSaveAsOptions_e.swSaveAsOptions_Silent, null, ref lErr, ref lWarn);
                return ok && File.Exists(stepPath);
            }
            catch
            {
                return false;
            }
        }

        private static void ActivatePartAndConfig(ISldWorks swApp, IModelDoc2 partDoc, string cfgName)
        {
            try
            {
                int lErr = 0;
                swApp.ActivateDoc3(partDoc.GetTitle(), false, 0, ref lErr);
                if (!string.IsNullOrEmpty(cfgName))
                {
                    IConfiguration cur = partDoc.ConfigurationManager.ActiveConfiguration;
                    if (cur != null && !string.Equals(cur.Name, cfgName, StringComparison.OrdinalIgnoreCase))
                        partDoc.ShowConfiguration2(cfgName);
                }
            }
            catch { }
        }

        private static bool KeepValidUniqueDim(IModelDoc2 drawModel, IDisplayDimension dd, HashSet<string> placed, string side, double overallMM, bool rejectEqualOverall)
        {
            if (dd == null) return false;
            double valMM = -1;
            try
            {
                IDimension dim = dd.GetDimension2(0);
                if (dim != null) valMM = Math.Abs(dim.SystemValue) * 1000.0;
            }
            catch { }

            bool del = false;
            if (valMM >= 0 && valMM < 0.2) del = true;
            if (!del && rejectEqualOverall && valMM > 0 && Math.Abs(valMM - overallMM) < 0.4) del = true;

            string key = side + "|" + valMM.ToString("0.0");
            if (!del && valMM >= 0.2)
            {
                if (!placed.Add(key)) del = true;
            }

            if (del)
            {
                try
                {
                    IAnnotation ann = dd.GetAnnotation() as IAnnotation;
                    if (ann != null)
                    {
                        drawModel.ClearSelection2(true);
                        ann.Select3(false, null);
                        drawModel.EditDelete();
                    }
                }
                catch { }
                return false;
            }
            return true;
        }

        private static void ApplyCleanGbDrawingPreferences(IModelDoc2 drawModel)
        {
            if (drawModel == null) return;
            try
            {
                // 1. Remove ugly trailing zeros (6.20 -> 6.2, 10.00 -> 10)
                drawModel.Extension.SetUserPreferenceInteger(
                    (int)swUserPreferenceIntegerValue_e.swDetailingDimTrailingZero,
                    (int)swUserPreferenceOption_e.swDetailingNoOptionSpecified,
                    (int)swDetailingDimTrailingZero_e.swDimRemoveTrailingZeroes);

                // 2. Force HORIZONTAL bent-leader text on BOTH Diameter & Radius dimensions in GB standard!
                int[] dimOpts = new int[]
                {
                    (int)swUserPreferenceOption_e.swDetailingDiameterDimension,
                    (int)swUserPreferenceOption_e.swDetailingRadiusDimension,
                    (int)swUserPreferenceOption_e.swDetailingHoleDimension
                };
                foreach (int opt in dimOpts)
                {
                    // Try GB solid horizontal bent leader (4) first; verify and fallback to broken horizontal bent leader (2) if template rejects 4
                    drawModel.Extension.SetUserPreferenceInteger(
                        (int)swUserPreferenceIntegerValue_e.swDetailingDimensionTextAndLeaderStyle,
                        opt,
                        (int)swDisplayDimensionLeaderText_e.swSolidLeaderHorizontalText);
                    int actual = drawModel.Extension.GetUserPreferenceInteger(
                        (int)swUserPreferenceIntegerValue_e.swDetailingDimensionTextAndLeaderStyle,
                        opt);
                    if (actual != (int)swDisplayDimensionLeaderText_e.swSolidLeaderHorizontalText &&
                        actual != (int)swDisplayDimensionLeaderText_e.swBrokenLeaderHorizontalText)
                    {
                        drawModel.Extension.SetUserPreferenceInteger(
                            (int)swUserPreferenceIntegerValue_e.swDetailingDimensionTextAndLeaderStyle,
                            opt,
                            (int)swDisplayDimensionLeaderText_e.swBrokenLeaderHorizontalText);
                    }
                }
            }
            catch { }
        }

        private static void ForceHorizontalBentLeader(IDisplayDimension dd, double tx, double ty)
        {
            if (dd == null) return;
            try
            {
                dd.SetBrokenLeader2(false, (int)swDisplayDimensionLeaderText_e.swSolidLeaderHorizontalText);
                int got = dd.GetBrokenLeader2();
                if (got != (int)swDisplayDimensionLeaderText_e.swSolidLeaderHorizontalText &&
                    got != (int)swDisplayDimensionLeaderText_e.swBrokenLeaderHorizontalText)
                {
                    dd.SetBrokenLeader2(false, (int)swDisplayDimensionLeaderText_e.swBrokenLeaderHorizontalText);
                }
                dd.SetBentLeaderLength(false, 0.006);
                IAnnotation ann = dd.GetAnnotation() as IAnnotation;
                if (ann != null) ann.SetPosition2(tx, ty, 0.0);
            }
            catch { }
        }

        private static void RelocateCollidingNativeHoleCallouts(
            List<IDisplayDimension> nativeDims,
            double sW,
            double sH,
            Rect2D geoRect,
            bool usedTop,
            bool usedBot,
            bool usedLeft,
            double topOuterY,
            double botOuterY,
            double leftOuterX,
            List<Rect2D> linearBands,
            List<Rect2D> otherViewRects,
            List<Rect2D> placedBoxes,
            List<Seg2D> placedLeaders)
        {
            if (nativeDims == null || nativeDims.Count == 0) return;

            const double halfW = 0.025;
            const double halfH = 0.0065;
            double geoCx = (geoRect.X1 + geoRect.X2) / 2.0;
            double geoCy = (geoRect.Y1 + geoRect.Y2) / 2.0;

            foreach (var dd in nativeDims)
            {
                try
                {
                    IAnnotation ann = dd.GetAnnotation() as IAnnotation;
                    if (ann == null) continue;
                    double[] pos = ann.GetPosition() as double[];
                    if (pos == null || pos.Length < 2) continue;

                    double curX = pos[0], curY = pos[1];
                    double anchorX = geoCx, anchorY = geoCy;
                    if (ann.GetLeaderCount() > 0)
                    {
                        double[] lp = ann.GetLeaderPointsAtIndex(0) as double[];
                        if (lp != null && lp.Length >= 2) { anchorX = lp[0]; anchorY = lp[1]; }
                    }

                    Rect2D curBox = new Rect2D(curX - halfW, curY - halfH, curX + halfW, curY + halfH);
                    bool collides = false;
                    foreach (var lb in linearBands)
                        if (RectsOverlap(curBox, lb)) { collides = true; break; }
                    if (!collides)
                        foreach (var pb in placedBoxes)
                            if (RectsOverlap(curBox, pb)) { collides = true; break; }
                    if (!collides && otherViewRects != null)
                        foreach (var ov in otherViewRects)
                            if (RectsOverlap(curBox, new Rect2D(ov.X1 - 0.004, ov.Y1 - 0.004, ov.X2 + 0.004, ov.Y2 + 0.004))) { collides = true; break; }

                    if (collides)
                    {
                        // Candidate clean slots: Bottom, Right, Top-above-linear, Bottom-right
                        var cands = new List<double[]>
                        {
                            new double[] { Clamp(anchorX + 0.016, geoRect.X1 + 0.010, sW - 0.036), usedBot ? botOuterY - 0.012 : geoRect.Y1 - 0.014 },
                            new double[] { geoRect.X2 + halfW + 0.010, Clamp(anchorY, geoRect.Y1 - 0.006, geoRect.Y2 + 0.006) },
                            new double[] { geoRect.X2 + halfW + 0.010, geoRect.Y1 - 0.012 },
                            new double[] { Clamp(anchorX + 0.016, geoRect.X1 + 0.010, sW - 0.036), usedTop ? topOuterY + 0.013 : geoRect.Y2 + 0.014 },
                            new double[] { Clamp(anchorX - 0.016, 0.048, geoRect.X2), usedBot ? botOuterY - 0.012 : geoRect.Y1 - 0.014 }
                        };

                        double bestX = curX, bestY = curY, bestScore = double.MaxValue;
                        foreach (var c in cands)
                        {
                            double tx = c[0], ty = c[1];
                            Rect2D b = new Rect2D(tx - halfW, ty - halfH, tx + halfW, ty + halfH);
                            double score = Math.Sqrt((tx - anchorX) * (tx - anchorX) + (ty - anchorY) * (ty - anchorY)) * 1000.0;
                            foreach (var lb in linearBands)
                                if (RectsOverlap(b, lb)) score += 260.0;
                            foreach (var pb in placedBoxes)
                                if (RectsOverlap(b, pb)) score += 240.0;
                            if (otherViewRects != null)
                                foreach (var ov in otherViewRects)
                                    if (RectsOverlap(b, new Rect2D(ov.X1 - 0.005, ov.Y1 - 0.005, ov.X2 + 0.005, ov.Y2 + 0.005))) score += 260.0;
                            if (RectsOverlap(b, new Rect2D(geoRect.X1 - 0.002, geoRect.Y1 - 0.002, geoRect.X2 + 0.002, geoRect.Y2 + 0.002))) score += 260.0;
                            if (tx < 0.046 || tx > sW - 0.032 || ty < 0.018 || ty > sH - 0.025) score += 320.0;
                            if (tx > sW - 0.195 && ty < 0.125) score += 280.0;

                            if (score < bestScore)
                            {
                                bestScore = score;
                                bestX = tx;
                                bestY = ty;
                            }
                        }

                        if (bestScore < 200.0)
                        {
                            ann.SetPosition2(bestX, bestY, 0.0);
                            curX = bestX;
                            curY = bestY;
                        }
                    }

                    placedBoxes.Add(new Rect2D(curX - halfW, curY - halfH, curX + halfW, curY + halfH));
                    placedLeaders.Add(new Seg2D(anchorX, anchorY, curX, curY));
                }
                catch { }
            }
        }

        private static bool PlaceSmartTidyCallout(
            IModelDoc2 drawModel,
            SelectData selData,
            List<ViewFeatureItem> grp,
            bool isDiameter,
            double sW,
            double sH,
            Rect2D geoRect,
            bool usedTop,
            bool usedBot,
            bool usedLeft,
            double topOuterY,
            double botOuterY,
            double leftOuterX,
            List<Rect2D> linearBands,
            List<Rect2D> otherViewRects,
            List<Rect2D> placedBoxes,
            List<Seg2D> placedLeaders,
            List<double[]> usedAnchors)
        {
            if (grp == null || grp.Count == 0) return false;

            const double halfW = 0.0165;
            const double halfH = 0.0046;
            double geoW = Math.Max(0.001, geoRect.X2 - geoRect.X1);
            double geoH = Math.Max(0.001, geoRect.Y2 - geoRect.Y1);

            ViewFeatureItem bestFeat = grp[0];
            double bestTx = Clamp(geoRect.X2 + halfW + 0.008, 0.044, sW - 0.030);
            double bestTy = Clamp(geoRect.Y2, 0.018, sH - 0.026);
            double bestScore = double.MaxValue;

            // Candidate exit directions: 0=Right, 1=Bottom-Right, 2=Bottom-Left, 3=Top-Right, 4=Top-Left, 5=Left
            foreach (var h in grp)
            {
                for (int mode = 0; mode < 6; mode++)
                {
                    double tx, ty, stepX = 0, stepY = 0;
                    bool isRightSide = (mode == 0);
                    bool isBotSide = (mode == 1 || mode == 2);
                    bool isTopSide = (mode == 3 || mode == 4);
                    bool isLeftSide = (mode == 5);

                    if (mode == 0) // Right (properly clear of geoRect.X2 + halfW!)
                    {
                        tx = geoRect.X2 + halfW + 0.008;
                        ty = Clamp(h.SheetY, geoRect.Y1 - 0.006, geoRect.Y2 + 0.006);
                        stepY = (h.SheetY >= (geoRect.Y1 + geoRect.Y2) / 2.0) ? -0.0105 : 0.0105;
                    }
                    else if (mode == 1) // Bottom leaning right
                    {
                        tx = Clamp(h.SheetX + 0.014, geoRect.X1 + 0.006, geoRect.X2 + halfW + 0.008);
                        ty = (usedBot ? botOuterY - halfH - 0.006 : geoRect.Y1 - halfH - 0.007);
                        stepY = -0.0105;
                    }
                    else if (mode == 2) // Bottom leaning left
                    {
                        tx = Clamp(h.SheetX - 0.014, 0.048, geoRect.X2);
                        ty = (usedBot ? botOuterY - halfH - 0.006 : geoRect.Y1 - halfH - 0.007);
                        stepY = -0.0105;
                    }
                    else if (mode == 3) // Top leaning right
                    {
                        tx = Clamp(h.SheetX + 0.014, geoRect.X1 + 0.006, geoRect.X2 + halfW + 0.008);
                        ty = (usedTop ? topOuterY + halfH + 0.006 : geoRect.Y2 + halfH + 0.007);
                        stepY = 0.0105;
                    }
                    else if (mode == 4) // Top leaning left
                    {
                        tx = Clamp(h.SheetX - 0.014, 0.048, geoRect.X2);
                        ty = (usedTop ? topOuterY + halfH + 0.006 : geoRect.Y2 + halfH + 0.007);
                        stepY = 0.0105;
                    }
                    else // Left (properly clear of leftOuterX - halfW!)
                    {
                        tx = (usedLeft ? leftOuterX - halfW - 0.008 : geoRect.X1 - halfW - 0.008);
                        ty = Clamp(h.SheetY, geoRect.Y1 - 0.006, geoRect.Y2 + 0.006);
                        stepY = (h.SheetY >= (geoRect.Y1 + geoRect.Y2) / 2.0) ? -0.0105 : 0.0105;
                    }

                    // Nudge cleanly if colliding with existing callouts, linear dim bands, or other views
                    double baseTx = tx, baseTy = ty;
                    bool resolved = false;
                    for (int tries = 0; tries < 6; tries++)
                    {
                        Rect2D candBox = new Rect2D(tx - halfW, ty - halfH, tx + halfW, ty + halfH);
                        if (!BoxCollidesAny(candBox, placedBoxes, linearBands, otherViewRects))
                        {
                            resolved = true;
                            break;
                        }
                        tx += stepX;
                        ty += stepY;
                    }

                    // Alternate horizontal shift along Top/Bottom corridor if vertical stack hits another view
                    if (!resolved && (isBotSide || isTopSide))
                    {
                        double hDir = (mode == 2 || mode == 4) ? -0.036 : 0.036;
                        double altTx = baseTx, altTy = baseTy;
                        for (int tries = 0; tries < 4; tries++)
                        {
                            altTx += hDir;
                            Rect2D candBox = new Rect2D(altTx - halfW, altTy - halfH, altTx + halfW, altTy + halfH);
                            if (!BoxCollidesAny(candBox, placedBoxes, linearBands, otherViewRects))
                            {
                                tx = altTx; ty = altTy; break;
                            }
                        }
                    }

                    // Compute candidate cleanliness score (lower is better!)
                    double dx = tx - h.SheetX, dy = ty - h.SheetY;
                    double distMM = Math.Sqrt(dx * dx + dy * dy) * 1000.0;
                    double score = distMM;

                    // Strongly reject shooting across the part body!
                    if (isRightSide && h.SheetX < geoRect.X1 + geoW * 0.45) score += 95.0;
                    if (isLeftSide && h.SheetX > geoRect.X1 + geoW * 0.55) score += 95.0;
                    if (isTopSide && h.SheetY < geoRect.Y1 + geoH * 0.45) score += 95.0;
                    if (isBotSide && h.SheetY > geoRect.Y1 + geoH * 0.55) score += 95.0;

                    // Prefer open sides without stacked linear dimensions
                    if (isLeftSide && usedLeft) score += 30.0;
                    if (isTopSide && usedTop) score += 24.0;
                    if (isBotSide && usedBot) score += 24.0;

                    // Strongly penalize crossing ANY existing leader line
                    Rect2D finalBox = new Rect2D(tx - halfW, ty - halfH, tx + halfW, ty + halfH);
                    foreach (var seg in placedLeaders)
                    {
                        if (SegmentsIntersect(h.SheetX, h.SheetY, tx, ty, seg.X1, seg.Y1, seg.X2, seg.Y2))
                            score += 180.0;
                        // Reject placing new text right across an existing leader line!
                        if (SegmentIntersectsRect(seg.X1, seg.Y1, seg.X2, seg.Y2, finalBox))
                            score += 220.0;
                    }

                    // Reject new leader shooting right through an existing callout's text box! (Fixes Image 4!)
                    foreach (var pb in placedBoxes)
                    {
                        if (RectsOverlap(finalBox, pb)) score += 240.0;
                        if (SegmentIntersectsRect(h.SheetX, h.SheetY, tx, ty, pb)) score += 220.0;
                    }

                    // Reject overlapping linear dimension bands!
                    if (linearBands != null)
                    {
                        foreach (var lb in linearBands)
                            if (RectsOverlap(finalBox, lb)) score += 230.0;
                    }

                    // Prefer picking a distinct neighboring hole for concentric counterbore pairs
                    foreach (var ua in usedAnchors)
                    {
                        double adx = h.SheetX - ua[0], ady = h.SheetY - ua[1];
                        if (adx * adx + ady * ady < 0.0015 * 0.0015)
                        {
                            score += 14.0;
                            break;
                        }
                    }

                    if (otherViewRects != null)
                    {
                        foreach (var ov in otherViewRects)
                        {
                            Rect2D padOv = new Rect2D(ov.X1 - 0.004, ov.Y1 - 0.004, ov.X2 + 0.004, ov.Y2 + 0.004);
                            if (RectsOverlap(finalBox, padOv)) score += 240.0;
                        }
                    }
                    Rect2D padGeo = new Rect2D(geoRect.X1 - 0.002, geoRect.Y1 - 0.002, geoRect.X2 + 0.002, geoRect.Y2 + 0.002);
                    if (RectsOverlap(finalBox, padGeo)) score += 240.0;

                    // Keep inside printable GB border, outside bottom-right title block & top-right iso zone
                    if (tx < 0.044 || tx > sW - 0.028 || ty < 0.016 || ty > sH - 0.025) score += 320.0;
                    if (tx > sW - 0.195 && ty < 0.125) score += 280.0;
                    if (tx > sW * 0.69 && ty > sH * 0.40) score += 160.0;

                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestFeat = h;
                        bestTx = tx;
                        bestTy = ty;
                    }
                }
            }

            bestTx = Clamp(bestTx, 0.044, sW - 0.028);
            bestTy = Clamp(bestTy, 0.016, sH - 0.025);

            drawModel.ClearSelection2(true);
            if (!SelectViewEntity(bestFeat.Entity, false, selData)) return false;

            IDisplayDimension dd = null;
            try
            {
                dd = drawModel.AddDimension2(bestTx, bestTy, 0.0) as IDisplayDimension;
                if (dd == null && isDiameter)
                    dd = drawModel.AddDiameterDimension2(bestTx, bestTy, 0.0) as IDisplayDimension;
                if (dd == null) return false;

                if (grp.Count > 1)
                {
                    string pre = dd.GetText((int)swDimensionTextParts_e.swDimensionTextPrefix) ?? "";
                    if (string.IsNullOrEmpty(pre)) pre = isDiameter ? "<MOD-DIAM>" : "R";
                    dd.SetText((int)swDimensionTextParts_e.swDimensionTextPrefix, grp.Count + "-" + pre);
                }

                ForceHorizontalBentLeader(dd, bestTx, bestTy);

                placedBoxes.Add(new Rect2D(bestTx - halfW, bestTy - halfH, bestTx + halfW, bestTy + halfH));
                placedLeaders.Add(new Seg2D(bestFeat.SheetX, bestFeat.SheetY, bestTx, bestTy));
                usedAnchors.Add(new double[] { bestFeat.SheetX, bestFeat.SheetY });
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool BoxCollidesAny(Rect2D candBox, List<Rect2D> placedBoxes, List<Rect2D> linearBands, List<Rect2D> otherViewRects)
        {
            if (placedBoxes != null)
                foreach (var pb in placedBoxes)
                    if (RectsOverlap(candBox, pb)) return true;
            if (linearBands != null)
                foreach (var lb in linearBands)
                    if (RectsOverlap(candBox, lb)) return true;
            if (otherViewRects != null)
                foreach (var ov in otherViewRects)
                    if (RectsOverlap(candBox, new Rect2D(ov.X1 - 0.004, ov.Y1 - 0.004, ov.X2 + 0.004, ov.Y2 + 0.004))) return true;
            return false;
        }

        private static bool SegmentIntersectsRect(double x1, double y1, double x2, double y2, Rect2D r)
        {
            // Endpoint inside rect (skip if segment starts inside rect? No, anchor is outside placed boxes!)
            if (x2 >= r.X1 && x2 <= r.X2 && y2 >= r.Y1 && y2 <= r.Y2) return true;
            if (SegmentsIntersect(x1, y1, x2, y2, r.X1, r.Y1, r.X2, r.Y1)) return true;
            if (SegmentsIntersect(x1, y1, x2, y2, r.X2, r.Y1, r.X2, r.Y2)) return true;
            if (SegmentsIntersect(x1, y1, x2, y2, r.X2, r.Y2, r.X1, r.Y2)) return true;
            if (SegmentsIntersect(x1, y1, x2, y2, r.X1, r.Y2, r.X1, r.Y1)) return true;
            return false;
        }

        private static bool RectsOverlap(Rect2D a, Rect2D b)
        {
            return a.X1 < b.X2 && a.X2 > b.X1 && a.Y1 < b.Y2 && a.Y2 > b.Y1;
        }

        private static double Cross2D(double ax, double ay, double bx, double by)
        {
            return ax * by - ay * bx;
        }

        private static bool SegmentsIntersect(double ax, double ay, double bx, double by, double cx, double cy, double dx, double dy)
        {
            double d1 = Cross2D(dx - cx, dy - cy, ax - cx, ay - cy);
            double d2 = Cross2D(dx - cx, dy - cy, bx - cx, by - cy);
            double d3 = Cross2D(bx - ax, by - ay, cx - ax, cy - ay);
            double d4 = Cross2D(bx - ax, by - ay, dx - ax, dy - ay);
            return (((d1 > 1e-9 && d2 < -1e-9) || (d1 < -1e-9 && d2 > 1e-9)) &&
                    ((d3 > 1e-9 && d4 < -1e-9) || (d3 < -1e-9 && d4 > 1e-9)));
        }

        private static int CollectNativeHoleCalloutsOnView(IView view, List<double> outDias, List<IDisplayDimension> outDims)
        {
            int cnt = 0;
            try
            {
                IDisplayDimension dd = view.GetFirstDisplayDimension5();
                while (dd != null)
                {
                    if (dd.IsHoleCallout())
                    {
                        cnt++;
                        if (outDims != null) outDims.Add(dd);
                        IDimension dim = dd.GetDimension2(0);
                        if (dim != null) outDias.Add(Math.Abs(dim.SystemValue) * 1000.0);
                    }
                    dd = dd.GetNext5();
                }
            }
            catch { }
            return cnt;
        }

        private static bool IsDiaCoveredByHoleWizard(double diaMM, List<double> viewDias, List<double> partHwDias)
        {
            if (viewDias != null)
                foreach (double d in viewDias)
                    if (Math.Abs(d - diaMM) <= 0.45) return true;
            if (partHwDias != null)
                foreach (double d in partHwDias)
                    if (Math.Abs(d - diaMM) <= 0.45) return true;
            return false;
        }

        private static void RecordPossibleTapDrill(double diaMM, HashSet<string> tapSet)
        {
            if (tapSet == null) return;
            if (Math.Abs(diaMM - 1.6) <= 0.08) tapSet.Add("Φ1.6(疑M2)");
            else if (Math.Abs(diaMM - 2.05) <= 0.08) tapSet.Add("Φ2.05(疑M2.5)");
            else if (Math.Abs(diaMM - 2.5) <= 0.08) tapSet.Add("Φ2.5(疑M3)");
            else if (Math.Abs(diaMM - 3.3) <= 0.08) tapSet.Add("Φ3.3(疑M4)");
            else if (Math.Abs(diaMM - 4.2) <= 0.08) tapSet.Add("Φ4.2(疑M5)");
            else if (Math.Abs(diaMM - 5.0) <= 0.08) tapSet.Add("Φ5.0(疑M6)");
            else if (Math.Abs(diaMM - 6.8) <= 0.10) tapSet.Add("Φ6.8(疑M8)");
            else if (Math.Abs(diaMM - 8.5) <= 0.10) tapSet.Add("Φ8.5(疑M10)");
            else if (Math.Abs(diaMM - 10.2) <= 0.10) tapSet.Add("Φ10.2(疑M12)");
        }

        private static bool SelectViewEntity(object entObj, bool append, SelectData selData)
        {
            if (entObj == null) return false;
            try
            {
                ISilhouetteEdge sil = entObj as ISilhouetteEdge;
                if (sil != null) return sil.Select2(append, selData);
                IEntity ent = entObj as IEntity;
                if (ent != null) return ent.Select4(append, selData);
            }
            catch { }
            return false;
        }

        private static bool IsCircleEntity(object entObj)
        {
            try
            {
                IEdge e = entObj as IEdge;
                if (e != null)
                {
                    ICurve c = e.GetCurve() as ICurve;
                    if (c != null && c.IsCircle() && IsFullCircleEdge(e)) return true;
                }
            }
            catch { }
            return false;
        }

        private static bool IsFullCircleEdge(IEdge edge)
        {
            try
            {
                IVertex v1 = edge.GetStartVertex() as IVertex;
                IVertex v2 = edge.GetEndVertex() as IVertex;
                if (v1 == null && v2 == null) return true;
                if (v1 != null && v2 != null)
                {
                    double[] p1 = v1.GetPoint() as double[];
                    double[] p2 = v2.GetPoint() as double[];
                    if (p1 != null && p2 != null)
                    {
                        double dx = p1[0] - p2[0], dy = p1[1] - p2[1], dz = p1[2] - p2[2];
                        if (Math.Sqrt(dx * dx + dy * dy + dz * dz) < 0.0001) return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static double GetEdgeArcSweep(IEdge edge)
        {
            try
            {
                ICurveParamData cpd = edge.GetCurveParams3();
                if (cpd != null) return Math.Abs(cpd.UMaxValue - cpd.UMinValue);
            }
            catch { }
            return 0;
        }

        private static void TransformPt2DWithSheet(IMathUtility math, IMathTransform compXf, IMathTransform viewXf, double xfScale, double x, double y, double z, out double outX, out double outY, out double sheetX, out double sheetY)
        {
            IMathPoint pt = math.CreatePoint(new double[] { x, y, z }) as IMathPoint;
            if (compXf != null) pt = pt.MultiplyTransform(compXf) as IMathPoint;
            pt = pt.MultiplyTransform(viewXf) as IMathPoint;
            double[] r = pt.ArrayData as double[];
            sheetX = r[0];
            sheetY = r[1];
            outX = r[0] / xfScale;
            outY = r[1] / xfScale;
        }

        private static void TransformVec3D(IMathUtility math, IMathTransform compXf, IMathTransform viewXf, double vx, double vy, double vz, out double ox, out double oy, out double oz)
        {
            ox = 0; oy = 0; oz = 0;
            try
            {
                IMathVector vec = math.CreateVector(new double[] { vx, vy, vz }) as IMathVector;
                if (compXf != null) vec = vec.MultiplyTransform(compXf) as IMathVector;
                vec = vec.MultiplyTransform(viewXf) as IMathVector;
                vec = vec.Normalise();
                double[] r = vec.ArrayData as double[];
                ox = r[0]; oy = r[1]; oz = r[2];
            }
            catch { }
        }

        private static void ConsiderBound(object ent, double val, ref double minV, ref double maxV, ref object entMin, ref object entMax, ref int prioMin, ref int prioMax, int prio)
        {
            const double TOL = 0.00015;
            if (val < minV - TOL) { minV = val; entMin = ent; prioMin = prio; }
            else if (Math.Abs(val - minV) <= TOL && prio > prioMin) { entMin = ent; prioMin = prio; }

            if (val > maxV + TOL) { maxV = val; entMax = ent; prioMax = prio; }
            else if (Math.Abs(val - maxV) <= TOL && prio > prioMax) { entMax = ent; prioMax = prio; }
        }

        private static List<ViewFeatureItem> CollectSortedUniqueCoords(List<ViewFeatureItem> items, bool useX, double lo, double hi, double tol)
        {
            var res = new List<ViewFeatureItem>();
            foreach (var it in items)
            {
                double cv = useX ? it.Vx : it.Vy;
                if (cv < lo || cv > hi) continue;
                bool dup = false;
                foreach (var ex in res)
                {
                    if (Math.Abs((useX ? ex.Vx : ex.Vy) - cv) <= tol) { dup = true; break; }
                }
                if (!dup) res.Add(it);
            }
            res.Sort((a, b) => (useX ? a.Vx : a.Vy).CompareTo(useX ? b.Vx : b.Vy));
            return res;
        }

        private static IView CreateIsoViewSafe(IDrawingDoc drawDoc, string partPath, double x, double y)
        {
            try
            {
                IView v = drawDoc.CreateDrawViewFromModelView3(partPath, "*等轴测", x, y, 0.0);
                if (v == null) v = drawDoc.CreateDrawViewFromModelView3(partPath, "*Isometric", x, y, 0.0);
                return v;
            }
            catch { return null; }
        }

        private static void FitIsoViewNicely(IView isoView, double sW, double sH)
        {
            double[] o = isoView.GetOutline() as double[];
            if (o == null || o.Length < 4) return;
            double vw = o[2] - o[0], vh = o[3] - o[1];
            if (vw <= 0 || vh <= 0) return;
            double ratio = Math.Min(1.0, Math.Min((sW * 0.23) / vw, (sH * 0.30) / vh));
            if (ratio < 0.95)
            {
                isoView.UseSheetScale = 0;
                isoView.ScaleDecimal = isoView.ScaleDecimal * ratio;
            }
            isoView.Position = new double[] { sW * 0.83, sH * 0.58 };
        }

        private static void AddTechRequirementsNote(IDrawingDoc drawDoc, double sW, double sH, string surfaceFinish, string hwSummary, string tapHint)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("技术要求：");
                sb.AppendLine("1. 未注形状及尺寸以 3D 数模为准；");
                sb.AppendLine("2. 未注线性公差按 GB/T 1804-m 级执行；");
                sb.Append("3. 零件锐边倒钝，去除毛刺飞边；");
                if (!string.IsNullOrWhiteSpace(surfaceFinish))
                    sb.Append("\r\n4. 表面处理：" + surfaceFinish.Trim() + "；");
                if (!string.IsNullOrEmpty(hwSummary))
                    sb.Append("\r\n【模型异型孔】" + hwSummary);

                double tx = sW >= 0.38 ? sW - 0.184 : sW - 0.175;
                double ty = !string.IsNullOrEmpty(hwSummary) ? 0.114 : 0.102;
                drawDoc.CreateText2(sb.ToString(), tx, ty, 0.0, 0.0028, 0.0);
            }
            catch { }
        }

        private static string BuildHeaderNote(string name, string bbox, string mat, string finish, int qty, bool isSM, double thickMM)
        {
            var sb = new StringBuilder();
            sb.Append("零件：").Append(name).Append("  |  外形(mm)：").Append(bbox);
            if (isSM && thickMM > 0) sb.Append("  |  板厚：T").Append(thickMM.ToString("0.##")).Append("mm");
            sb.Append("  |  材质：").Append(mat);
            if (!string.IsNullOrWhiteSpace(finish)) sb.Append("  |  表面：").Append(finish.Trim());
            sb.Append("  |  数量：x").Append(qty);
            return sb.ToString();
        }

        private static string GetAssemblyBoxStr(IModelDoc2 asmDoc)
        {
            try
            {
                double[] box = ((IAssemblyDoc)asmDoc).GetBox(0) as double[];
                if (box != null && box.Length >= 6)
                {
                    return string.Format("{0:0.0}x{1:0.0}x{2:0.0}",
                        Math.Abs(box[3] - box[0]) * 1000.0,
                        Math.Abs(box[4] - box[1]) * 1000.0,
                        Math.Abs(box[5] - box[2]) * 1000.0);
                }
            }
            catch { }
            return "-";
        }

        private static void PickStandardScale(double rawScale, out double n, out double d)
        {
            if (rawScale >= 1.90) { n = 2; d = 1; }
            else if (rawScale >= 0.92) { n = 1; d = 1; }
            else if (rawScale >= 0.46) { n = 1; d = 2; }
            else if (rawScale >= 0.36) { n = 2; d = 5; }
            else if (rawScale >= 0.175) { n = 1; d = 5; }
            else if (rawScale >= 0.088) { n = 1; d = 10; }
            else if (rawScale >= 0.045) { n = 1; d = 20; }
            else if (rawScale >= 0.018) { n = 1; d = 50; }
            else { n = 1; d = 100; }
        }

        private static double Clamp(double v, double lo, double hi)
        {
            if (v < lo) return lo;
            if (v > hi) return hi;
            return v;
        }

        private static void WriteExportBomCsv(string path, List<string[]> rows)
        {
            var sb = new StringBuilder();
            sb.AppendLine("序号,零件名称,工艺类型,数量,材质,表面处理,板厚,外形尺寸(mm),备注");
            foreach (var r in rows)
                sb.AppendLine(string.Join(",", r.Select(ScannerEngine.CsvCell).ToArray()));
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        }
    }
}
