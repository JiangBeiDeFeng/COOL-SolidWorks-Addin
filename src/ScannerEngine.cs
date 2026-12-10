using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace COOL_SW_Addin
{
    public static class ScannerEngine
    {
        public static readonly string[] DefaultExcludeKeywords = new string[]
        {
            "标准件","外购件","外购","采购件","紧固件","螺栓","螺钉","螺母","六角丝","垫圈","垫片","挡圈","铆钉",
            "轴承","气缸","导轨","滑块","丝杠","联轴器","电机","减速机","传感器","开关","接头","气管",
            "拖链","脚杯","脚轮","福马轮","福马脚轮","万向轮","合页","铰链","拉手","把手","门锁","锁扣",
            "插销","磁吸","碰珠","角码","端盖","封条","胶条","按钮","急停","触摸屏","机器人","夹爪","气杆",
            "Terminal","GB_","ISO_","DIN_","MISUMI","SMC","AIRTAC","FPLT","M2x","M3x","M4x","M5x","M6x","M8x","M10x","M12x",
            "screw","hexagon socket","washer","bearing"
        };

        public static readonly string[] ProfileKeywords = new string[]
        {
            "铝型材","型材","方通","方管","矩管","2020","3030","4040","4080","6060","8080"
        };

        public static readonly string[] CustomFabNameKeywords = new string[]
        {
            "支架","安装板","固定板","固定座","底板","底座","垫板","垫块","转接板","转接件","连接板",
            "支撑","支座","护罩","挡板","盖板","侧板","背板","面板","门板","滑槽","治具","夹具",
            "快换板","立柱","机架","箱体","法兰","压块","限位块"
        };

        public static HashSet<string> SnapshotOpenDocs(ISldWorks swApp)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                object[] docs = swApp.GetDocuments() as object[];
                if (docs != null)
                {
                    foreach (object o in docs)
                    {
                        IModelDoc2 m = o as IModelDoc2;
                        if (m != null)
                        {
                            string p = m.GetPathName();
                            if (!string.IsNullOrEmpty(p)) set.Add(p);
                        }
                    }
                }
            }
            catch { }
            return set;
        }

        public static IModelDoc2 AcquirePartDoc(ISldWorks swApp, string partPath, HashSet<string> openDocsBefore, out bool openedByUs)
        {
            openedByUs = false;
            try
            {
                IModelDoc2 existing = swApp.GetOpenDocumentByName(partPath) as IModelDoc2;
                if (existing != null) return existing;

                int lErr = 0, lWarn = 0;
                IModelDoc2 m = swApp.OpenDoc6(partPath, (int)swDocumentTypes_e.swDocPART, (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref lErr, ref lWarn);
                if (m != null)
                {
                    openedByUs = !openDocsBefore.Contains(partPath);
                }
                return m;
            }
            catch
            {
                return null;
            }
        }

        private static bool IsActuallySuppressed(IComponent2 comp)
        {
            try
            {
                return comp.GetSuppression2() == (int)swComponentSuppressionState_e.swComponentSuppressed;
            }
            catch
            {
                try { return comp.IsSuppressed(); } catch { return false; }
            }
        }

        private static void ResolveVisibleLightweightRecursive(
            IModelDoc2 activeDoc,
            IAssemblyDoc asm,
            IComponent2 comp,
            bool onlyVisible,
            Action<string> onProgress,
            StringBuilder diagLog,
            int depth)
        {
            if (comp == null || depth > 16) return;

            int supp = -1;
            try { supp = comp.GetSuppression2(); } catch { }
            string cName = "";
            string cPath = "";
            try { cName = comp.Name2 ?? ""; } catch { }
            try { cPath = comp.GetPathName() ?? ""; } catch { }

            if (supp == (int)swComponentSuppressionState_e.swComponentSuppressed)
            {
                if (depth == 0 && diagLog != null)
                    diagLog.AppendLine(string.Format("  [TOP] {0} | Supp={1} | SKIP_SUPPRESSED", cName, supp));
                return;
            }

            string visReason = "OK";
            bool isVis = !onlyVisible || IsComponentTrulyVisible(comp, out visReason);
            if (!isVis)
            {
                if (depth == 0 && diagLog != null)
                    diagLog.AppendLine(string.Format("  [TOP] {0} | Supp={1} | SKIP_HIDDEN({2})", cName, supp, visReason));
                return;
            }

            bool isLight = (supp == (int)swComponentSuppressionState_e.swComponentLightweight ||
                            supp == (int)swComponentSuppressionState_e.swComponentFullyLightweight);
            bool isAsm = cPath.EndsWith(".sldasm", StringComparison.OrdinalIgnoreCase);
            bool modelNull = false;
            try { modelNull = (comp.GetModelDoc2() == null); } catch { }

            int suppBefore = supp;
            string resolveTrace = "already_resolved";
            if (isLight || (isAsm && modelNull))
            {
                if (onProgress != null) onProgress("正在还原可见轻化子装配：" + cName);
                int rc1 = -1;
                try { rc1 = comp.SetSuppression2((int)swComponentSuppressionState_e.swComponentFullyResolved); } catch { }
                try { supp = comp.GetSuppression2(); } catch { }
                resolveTrace = "SetSupp2(2)->rc=" + rc1 + ",after=" + supp;

                if (supp == (int)swComponentSuppressionState_e.swComponentLightweight ||
                    supp == (int)swComponentSuppressionState_e.swComponentFullyLightweight)
                {
                    int rc2 = -1;
                    try { rc2 = comp.SetSuppression2((int)swComponentSuppressionState_e.swComponentResolved); } catch { }
                    try { supp = comp.GetSuppression2(); } catch { }
                    resolveTrace += "; SetSupp2(3)->rc=" + rc2 + ",after=" + supp;
                }

                if (supp == (int)swComponentSuppressionState_e.swComponentLightweight ||
                    supp == (int)swComponentSuppressionState_e.swComponentFullyLightweight)
                {
                    bool rc3 = false;
                    try
                    {
                        rc3 = asm.SetComponentState(
                            (int)swComponentSuppressionState_e.swComponentFullyResolved,
                            new object[] { comp },
                            (int)swInConfigurationOpts_e.swThisConfiguration,
                            null,
                            false);
                    }
                    catch { }
                    try { supp = comp.GetSuppression2(); } catch { }
                    resolveTrace += "; SetCompState->rc=" + rc3 + ",after=" + supp;
                }

                if (supp == (int)swComponentSuppressionState_e.swComponentLightweight ||
                    supp == (int)swComponentSuppressionState_e.swComponentFullyLightweight)
                {
                    bool rc4 = false;
                    try
                    {
                        activeDoc.ClearSelection2(true);
                        if (comp.Select4(false, null, false))
                            rc4 = asm.SetComponentSuppression((int)swComponentSuppressionState_e.swComponentFullyResolved);
                        activeDoc.ClearSelection2(true);
                    }
                    catch { }
                    try { supp = comp.GetSuppression2(); } catch { }
                    resolveTrace += "; Select+SetCompSupp->rc=" + rc4 + ",after=" + supp;
                }
            }

            object[] children = null;
            try { children = comp.GetChildren() as object[]; } catch { }

            if (depth == 0 && diagLog != null)
            {
                diagLog.AppendLine(string.Format("  [TOP] {0} | SuppBefore={1} | SuppAfter={2} | Children={3} | {4}",
                    cName, suppBefore, supp, children == null ? 0 : children.Length, resolveTrace));
            }

            if (children != null)
            {
                foreach (object ch in children)
                    ResolveVisibleLightweightRecursive(activeDoc, asm, ch as IComponent2, onlyVisible, onProgress, diagLog, depth + 1);
            }
        }

        private static void CollectComponentsRecursive(
            IComponent2 comp,
            bool onlyVisible,
            List<IComponent2> list,
            HashSet<string> seenNames,
            ref int skippedHidden,
            int depth)
        {
            if (comp == null || depth > 24) return;
            if (IsActuallySuppressed(comp)) return;
            try { if (comp.IsEnvelope() || comp.ExcludeFromBOM) return; } catch { }

            if (onlyVisible)
            {
                string r;
                if (!IsComponentTrulyVisible(comp, out r))
                {
                    skippedHidden++;
                    return;
                }
            }

            string cName = "";
            try { cName = comp.Name2 ?? ""; } catch { }
            if (string.IsNullOrEmpty(cName) || seenNames.Add(cName))
            {
                list.Add(comp);
            }

            object[] children = null;
            try { children = comp.GetChildren() as object[]; } catch { }
            if (children != null)
            {
                foreach (object ch in children)
                    CollectComponentsRecursive(ch as IComponent2, onlyVisible, list, seenNames, ref skippedHidden, depth + 1);
            }
        }

        public static bool IsComponentTrulyVisible(IComponent2 comp, out string diagReason)
        {
            diagReason = "OK";
            IComponent2 curr = comp;
            int guard = 0;
            while (curr != null && guard < 32)
            {
                guard++;
                try
                {
                    if (curr.IsRoot()) break;
                    if (IsActuallySuppressed(curr)) { diagReason = "Suppressed:" + curr.Name2; return false; }

                    bool checkedByDs = false;
                    try
                    {
                        int[] dsVis = curr.GetVisibilityInAsmDisplayStates((int)swDisplayStateOpts_e.swThisDisplayState, null) as int[];
                        if (dsVis != null && dsVis.Length > 0)
                        {
                            checkedByDs = true;
                            if (dsVis[0] == (int)swComponentVisibilityState_e.swComponentHidden)
                            {
                                diagReason = "DisplayStateHidden:" + curr.Name2;
                                return false;
                            }
                        }
                    }
                    catch { }

                    if (!checkedByDs)
                    {
                        if (curr.IsHidden(false))
                        {
                            diagReason = "IsHidden:" + curr.Name2;
                            return false;
                        }
                    }
                }
                catch { }

                try { curr = curr.GetParent(); } catch { break; }
            }
            return true;
        }

        public static ScanResult ScanActiveDocument(ISldWorks swApp, string defaultMaterial, bool onlyVisible, Action<string> onProgress)
        {
            var result = new ScanResult();
            IModelDoc2 activeDoc = swApp.ActiveDoc as IModelDoc2;
            if (activeDoc == null)
                throw new InvalidOperationException("请先在 SolidWorks 中打开一个装配体（.SLDASM）或零件（.SLDPRT）。");

            int docType = activeDoc.GetType();
            if (docType != (int)swDocumentTypes_e.swDocASSEMBLY && docType != (int)swDocumentTypes_e.swDocPART)
                throw new InvalidOperationException("当前窗口不是装配体或零件，请切换到装配体或零件窗口后再扫描。");

            string activePath = activeDoc.GetPathName();
            if (string.IsNullOrEmpty(activePath))
                throw new InvalidOperationException("当前文档尚未保存，请先保存文件（Ctrl+S）后再扫描。");

            result.SourceName = Path.GetFileNameWithoutExtension(activePath);
            result.SourceRootDir = Path.GetDirectoryName(activePath);
            result.IsFromAssembly = (docType == (int)swDocumentTypes_e.swDocASSEMBLY);
            result.ActiveDocTitle = activeDoc.GetTitle();

            var openBefore = SnapshotOpenDocs(swApp);
            var map = new Dictionary<string, PartItem>(StringComparer.OrdinalIgnoreCase);
            var virtualSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (docType == (int)swDocumentTypes_e.swDocASSEMBLY)
            {
                IAssemblyDoc asm = (IAssemblyDoc)activeDoc;
                var diagLog = new StringBuilder();
                diagLog.AppendLine("ScanTime=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " | Doc=" + activePath + " | OnlyVisible=" + onlyVisible);

                // 关键修复(v1.3)：大型装配体模式下子装配处于轻化(蓝色羽毛)状态，GetComponents(false)看不到其内部零件。
                // 先选择性还原所有【可见且未压缩】的轻化子装配（绝不还原已隐藏/压缩的如龙门架子装配！）
                object[] topComps = asm.GetComponents(true) as object[];
                diagLog.AppendLine("TopComps=" + (topComps == null ? 0 : topComps.Length));
                if (topComps != null)
                {
                    foreach (object to in topComps)
                    {
                        ResolveVisibleLightweightRecursive(activeDoc, asm, to as IComponent2, onlyVisible, onProgress, diagLog, 0);
                    }
                }
                try { activeDoc.ClearSelection2(true); } catch { }

                // 通过顶层树递归采集 + GetComponents(false) 补充，确保新还原的子装配内部零件 100% 全部扫到
                var collected = new List<IComponent2>();
                var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int skippedHidden = 0;

                if (topComps != null)
                {
                    foreach (object to in topComps)
                    {
                        CollectComponentsRecursive(to as IComponent2, onlyVisible, collected, seenNames, ref skippedHidden, 0);
                    }
                }

                object[] rawComps = asm.GetComponents(false) as object[];
                if (rawComps != null)
                {
                    foreach (object ro in rawComps)
                    {
                        IComponent2 rc = ro as IComponent2;
                        if (rc == null) continue;
                        string rn = "";
                        try { rn = rc.Name2 ?? ""; } catch { }
                        if (!string.IsNullOrEmpty(rn) && seenNames.Contains(rn)) continue;
                        if (IsActuallySuppressed(rc)) continue;
                        try { if (rc.IsEnvelope() || rc.ExcludeFromBOM) continue; } catch { }
                        string visR;
                        if (onlyVisible && !IsComponentTrulyVisible(rc, out visR))
                        {
                            skippedHidden++;
                            continue;
                        }
                        if (!string.IsNullOrEmpty(rn)) seenNames.Add(rn);
                        collected.Add(rc);
                    }
                }

                diagLog.AppendLine("CollectedVisibleNodes=" + collected.Count + " | RawGetComps=" + (rawComps == null ? 0 : rawComps.Length) + " | SkippedHidden=" + skippedHidden);

                int idx = 0;
                foreach (IComponent2 comp in collected)
                {
                    idx++;
                    if (comp == null) continue;

                    string cPath = comp.GetPathName();
                    string cName = comp.Name2;
                    string cCfg = comp.ReferencedConfiguration ?? "";

                    if (idx <= 15)
                    {
                        int suppRaw = -99;
                        try { suppRaw = comp.GetSuppression2(); } catch { }
                        diagLog.AppendLine(string.Format("  [NODE {0}] {1} | Supp={2} | Ext={3}",
                            idx, cName, suppRaw, string.IsNullOrEmpty(cPath) ? "(empty)" : Path.GetExtension(cPath)));
                    }

                    if (comp.IsVirtual || string.IsNullOrEmpty(cPath))
                    {
                        if (!string.IsNullOrEmpty(cName) && virtualSeen.Add(cName))
                            result.VirtualParts.Add(cName);
                        continue;
                    }

                    if (!string.Equals(Path.GetExtension(cPath), ".sldprt", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!File.Exists(cPath)) continue;

                    string key = cPath.ToLowerInvariant() + "|" + cCfg.ToLowerInvariant();
                    PartItem exist;
                    if (map.TryGetValue(key, out exist))
                    {
                        exist.Quantity++;
                        continue;
                    }

                    if (onProgress != null)
                        onProgress(string.Format("扫描组件 ({0}/{1}): {2}", idx, collected.Count, Path.GetFileNameWithoutExtension(cPath)));

                    bool openedHere = false;
                    IModelDoc2 partDoc = comp.GetModelDoc2() as IModelDoc2;
                    if (partDoc == null)
                    {
                        partDoc = AcquirePartDoc(swApp, cPath, openBefore, out openedHere);
                    }
                    if (partDoc == null) continue;

                    PartItem item = AnalyzeAndClassifyPart(partDoc, cPath, cCfg, cName, defaultMaterial, true);
                    map[key] = item;

                    if (openedHere)
                    {
                        try { swApp.CloseDoc(partDoc.GetTitle()); } catch { }
                    }
                }

                diagLog.AppendLine("ResultUnique=" + map.Count + " | SkippedHidden=" + skippedHidden);
                try
                {
                    string dllDir = Path.GetDirectoryName(typeof(ScannerEngine).Assembly.Location) ?? "";
                    File.WriteAllText(Path.Combine(dllDir, "last_scan_debug.log"), diagLog.ToString(), Encoding.UTF8);
                }
                catch { }
            }
            else
            {
                string cfg = "";
                try { cfg = activeDoc.ConfigurationManager.ActiveConfiguration.Name; } catch { }
                PartItem item = AnalyzeAndClassifyPart(activeDoc, activePath, cfg, "", defaultMaterial, true);
                item.Selected = true;
                map[activePath.ToLowerInvariant()] = item;
            }

            result.Items = SortPartItems(map.Values);
            return result;
        }

        public static ScanResult ScanFolder(ISldWorks swApp, string folderPath, string defaultMaterial, Action<string> onProgress)
        {
            if (string.IsNullOrEmpty(folderPath) || !Directory.Exists(folderPath))
                throw new DirectoryNotFoundException("未找到目录：" + folderPath);

            var result = new ScanResult();
            result.SourceName = new DirectoryInfo(folderPath).Name;
            result.SourceRootDir = folderPath;
            result.IsFromAssembly = false;

            var qtyLookup = LoadQtyTable(folderPath);
            var openBefore = SnapshotOpenDocs(swApp);

            string[] files = Directory.GetFiles(folderPath)
                .Where(f => !Path.GetFileName(f).StartsWith("~$"))
                .Where(f =>
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    return ext == ".sldprt" || ext == ".step" || ext == ".stp";
                })
                .OrderBy(f => Path.GetFileName(f), StringComparer.CurrentCultureIgnoreCase)
                .ToArray();

            var list = new List<PartItem>();
            for (int i = 0; i < files.Length; i++)
            {
                string f = files[i];
                string ext = Path.GetExtension(f).ToLowerInvariant();
                string baseName = Path.GetFileNameWithoutExtension(f);
                int qty = 1;
                if (qtyLookup.ContainsKey(baseName)) qty = qtyLookup[baseName];

                if (onProgress != null)
                    onProgress(string.Format("扫描文件 ({0}/{1}): {2}", i + 1, files.Length, baseName));

                if (ext == ".sldprt")
                {
                    bool openedHere;
                    IModelDoc2 partDoc = AcquirePartDoc(swApp, f, openBefore, out openedHere);
                    if (partDoc != null)
                    {
                        PartItem item = AnalyzeAndClassifyPart(partDoc, f, "", "", defaultMaterial, true);
                        item.Quantity = qty;
                        item.Selected = true; // 文件夹里的文件默认全选
                        list.Add(item);

                        if (openedHere)
                        {
                            try { swApp.CloseDoc(partDoc.GetTitle()); } catch { }
                        }
                    }
                }
                else
                {
                    var item = new PartItem();
                    item.Selected = true;
                    item.Name = baseName;
                    item.Category = "STEP加工件";
                    item.Quantity = qty;
                    item.Material = string.IsNullOrWhiteSpace(defaultMaterial) ? "待指定材质" : defaultMaterial.Trim();
                    item.BBoxStr = "(导出时计算)";
                    item.FeatureSummary = "STEP 外部数模";
                    item.Reason = "文件夹 STEP/STP 加工件";
                    item.FilePath = f;
                    item.IsStepSource = true;
                    item.IsNativePart = false;
                    item.IsSheetMetal = false;
                    list.Add(item);
                }
            }

            result.Items = SortPartItems(list);
            return result;
        }

        public static PartItem AnalyzeAndClassifyPart(IModelDoc2 partDoc, string filePath, string cfgName, string compName, string defaultMaterial, bool isNative)
        {
            var item = new PartItem();
            item.FilePath = filePath;
            item.ConfigName = cfgName ?? "";
            item.ComponentName = compName ?? "";
            item.Name = Path.GetFileNameWithoutExtension(filePath);
            item.Quantity = 1;
            item.IsNativePart = isNative;
            item.IsStepSource = !isNative;

            IPartDoc part = (IPartDoc)partDoc;

            // 1. Sheet Metal & Thickness
            bool isSM = false;
            double thickMM = 0;
            try
            {
                object[] bodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true) as object[];
                if (bodies != null)
                {
                    foreach (object bo in bodies)
                    {
                        IBody2 b = bo as IBody2;
                        if (b != null && b.IsSheetMetal())
                        {
                            isSM = true;
                            break;
                        }
                    }
                }
            }
            catch { }

            int nativeCnt = 0;
            int importCnt = 0;
            bool isWeldProf = false;
            var hwNames = new List<string>();
            var hwSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                IFeature feat = partDoc.FirstFeature() as IFeature;
                while (feat != null)
                {
                    string ft = feat.GetTypeName2() ?? "";
                    if (ft == "SheetMetal" || ft == "FlatPattern" || ft == "SMBaseFlange" || ft == "SM3dBend"
                        || ft == "SMMiteredFlange" || ft == "EdgeFlange" || ft == "ConvertSolid" || ft == "SMConvert"
                        || ft == "Sheet-Metal" || ft == "SheetMetalFolder")
                        isSM = true;

                    if (ft == "SheetMetal" && thickMM <= 0)
                    {
                        try
                        {
                            ISheetMetalFeatureData smData = feat.GetDefinition() as ISheetMetalFeatureData;
                            if (smData != null && smData.Thickness > 0)
                                thickMM = smData.Thickness * 1000.0;
                        }
                        catch { }
                    }

                    if (ft == "HoleWzd")
                    {
                        nativeCnt++;
                        try
                        {
                            IWizardHoleFeatureData2 hw = feat.GetDefinition() as IWizardHoleFeatureData2;
                            if (hw != null)
                            {
                                string sz = (hw.FastenerSize ?? "").Trim();
                                string lbl = string.IsNullOrEmpty(sz) ? (feat.Name ?? "").Trim() : sz;
                                if (!string.IsNullOrEmpty(lbl) && hwSeen.Add(lbl)) hwNames.Add(lbl);
                                AddUniqueDia(item.HoleWizardDias, hw.TapDrillDiameter * 1000.0);
                                AddUniqueDia(item.HoleWizardDias, hw.ThruTapDrillDiameter * 1000.0);
                                AddUniqueDia(item.HoleWizardDias, hw.CounterBoreDiameter * 1000.0);
                            }
                        }
                        catch { }
                    }
                    else if (IsNativeModelingFeature(ft))
                    {
                        nativeCnt++;
                    }
                    else if (ft == "WeldMemberFeat")
                    {
                        isWeldProf = true;
                    }
                    else if (IsImportedFeature(ft))
                    {
                        importCnt++;
                    }

                    feat = feat.GetNextFeature() as IFeature;
                }
            }
            catch { }

            if (isSM && thickMM <= 0)
            {
                string tProp = ReadAnyCustomProp(partDoc, cfgName, new string[] { "钣金厚度", "Sheet Metal Thickness", "板厚", "厚度", "Thickness" });
                double parsed;
                if (double.TryParse(tProp, out parsed) && parsed > 0) thickMM = parsed;
            }

            item.IsSheetMetal = isSM;
            item.ThicknessMM = thickMM;
            item.HoleSummary = string.Join("、", hwNames);

            // 2. Material
            string mat = "";
            try
            {
                string db = "";
                mat = part.GetMaterialPropertyName2(cfgName ?? "", out db) ?? "";
                if (string.IsNullOrWhiteSpace(mat))
                    mat = part.GetMaterialPropertyName2("", out db) ?? "";
            }
            catch { }
            if (string.IsNullOrWhiteSpace(mat))
                mat = ReadAnyCustomProp(partDoc, cfgName, new string[] { "材料", "材质", "Material" });
            if (string.IsNullOrWhiteSpace(mat) || mat.Contains("未指定"))
                mat = string.IsNullOrWhiteSpace(defaultMaterial) ? "待指定材质" : defaultMaterial.Trim();
            item.Material = mat.Trim();

            // 3. 3D Bounding Box (mm)
            try
            {
                double[] box = part.GetPartBox(true) as double[];
                if (box != null && box.Length >= 6)
                {
                    double dx = Math.Abs(box[3] - box[0]) * 1000.0;
                    double dy = Math.Abs(box[4] - box[1]) * 1000.0;
                    double dz = Math.Abs(box[5] - box[2]) * 1000.0;
                    item.BBoxStr = string.Format("{0:0.0}x{1:0.0}x{2:0.0}", dx, dy, dz);
                }
            }
            catch { }

            // 4. Feature Summary
            if (isSM)
                item.FeatureSummary = "钣金" + (thickMM > 0 ? "(" + item.ThicknessText + ")" : "");
            else if (isWeldProf)
                item.FeatureSummary = "焊件型材";
            else if (nativeCnt > 0)
                item.FeatureSummary = string.Format("原生建模({0}特征)", nativeCnt);
            else if (importCnt > 0)
                item.FeatureSummary = "仅外部导入实体";
            else
                item.FeatureSummary = "实体零件";

            if (!string.IsNullOrEmpty(item.HoleSummary))
                item.FeatureSummary += " | " + item.HoleSummary;

            // 5. Smart 5-Bucket Classification
            bool hasCustomFabName = (isSM || nativeCnt > 0) && MatchesAnyKeyword(item.Name, CustomFabNameKeywords);
            string exclReason = GetExcludeReason(filePath, item.Name, partDoc, hasCustomFabName);
            if (!string.IsNullOrEmpty(exclReason))
            {
                item.Category = "标准外购件";
                item.Reason = exclReason;
                item.Selected = false;
            }
            else if (isSM)
            {
                item.Category = "钣金加工件";
                item.Reason = "检测到钣金特征/实体";
                item.Selected = true;
            }
            else if (isWeldProf || MatchesAnyKeyword(item.Name, ProfileKeywords))
            {
                item.Category = "型材焊件";
                item.Reason = isWeldProf ? "含焊件型材特征" : "文件名含型材关键词";
                item.Selected = false;
            }
            else if (nativeCnt == 0 || importCnt > 0 && nativeCnt == 0)
            {
                item.Category = "外部导入(待确认)";
                item.Reason = "无原生拉伸/切除特征(常见于导入的模组/外购件3D)";
                item.FeatureSummary = "外部导入实体";
                item.Selected = false;
            }
            else if (item.Name.EndsWith(".step", StringComparison.OrdinalIgnoreCase)
                     || item.Name.EndsWith(".stp", StringComparison.OrdinalIgnoreCase)
                     || item.Name.EndsWith(".igs", StringComparison.OrdinalIgnoreCase))
            {
                item.Category = "外部导入(待确认)";
                item.Reason = "文件名含 .STEP/.STP(疑外部导入模组零件)";
                item.Selected = false;
            }
            else
            {
                item.Category = "机加加工件";
                item.Reason = "含原生实体建模特征";
                item.Selected = true;
            }

            return item;
        }

        public static void HighlightComponentInViewport(ISldWorks swApp, PartItem item)
        {
            if (swApp == null || item == null || string.IsNullOrEmpty(item.ComponentName)) return;
            try
            {
                IModelDoc2 doc = swApp.ActiveDoc as IModelDoc2;
                if (doc == null || doc.GetType() != (int)swDocumentTypes_e.swDocASSEMBLY) return;
                doc.ClearSelection2(true);
                string title = Path.GetFileNameWithoutExtension(doc.GetPathName());
                string selName = item.ComponentName + "@" + title;
                if (!doc.Extension.SelectByID2(selName, "COMPONENT", 0, 0, 0, false, 0, null, 0))
                {
                    doc.Extension.SelectByID2(item.ComponentName, "COMPONENT", 0, 0, 0, false, 0, null, 0);
                }
            }
            catch { }
        }

        public static string CopySelectedPartsToFolder(List<PartItem> allItems, string sourceRootDir, string sourceName, out int copiedCount)
        {
            copiedCount = 0;
            string timeTag = DateTime.Now.ToString("yyyyMMdd_HHmm");
            string outRoot = Path.Combine(sourceRootDir, "COOL_提取加工件_" + SanitizeFileName(sourceName) + "_" + timeTag);
            string fabDir = Path.Combine(outRoot, "待出图_加工件副本");
            Directory.CreateDirectory(fabDir);

            var qtySb = new StringBuilder();
            foreach (var it in allItems)
            {
                qtySb.AppendLine(it.Name + "\t" + it.Quantity);
                if (it.Selected && File.Exists(it.FilePath))
                {
                    try
                    {
                        File.Copy(it.FilePath, Path.Combine(fabDir, Path.GetFileName(it.FilePath)), true);
                        copiedCount++;
                    }
                    catch { }
                }
            }

            File.WriteAllText(Path.Combine(fabDir, "_数量表.txt"), qtySb.ToString(), Encoding.GetEncoding(936));
            WriteScanCsv(Path.Combine(outRoot, "加工件清单_发加工厂.csv"), allItems);
            return outRoot;
        }

        public static void WriteScanCsv(string csvPath, List<PartItem> items)
        {
            var sb = new StringBuilder();
            sb.AppendLine("序号,零件名称,工艺类型,数量,材质,表面处理,板厚,外形尺寸(mm),备注");
            int idx = 0;
            foreach (var it in items)
            {
                if (!it.Selected) continue;
                idx++;
                string mat = (string.IsNullOrWhiteSpace(it.Material) || it.Material == "待指定材质") ? "" : it.Material.Trim();
                string finish = (it.SurfaceFinish ?? "").Trim();
                string thick = (it.IsSheetMetal && it.ThicknessMM > 0) ? it.ThicknessText : "";
                string box = (it.BBoxStr == "-" || it.BBoxStr == "(导出时计算)") ? "" : it.BBoxStr;
                sb.AppendLine(string.Join(",", new string[]
                {
                    CsvCell(idx.ToString()),
                    CsvCell(it.Name),
                    CsvCell(it.IsSheetMetal ? "钣金件" : "机加件"),
                    CsvCell(it.Quantity.ToString()),
                    CsvCell(mat),
                    CsvCell(finish),
                    CsvCell(thick),
                    CsvCell(box),
                    ""
                }));
            }
            File.WriteAllText(csvPath, sb.ToString(), new UTF8Encoding(true));
        }

        public static string ReadAnyCustomProp(IModelDoc2 doc, string cfgName, string[] propNames)
        {
            try
            {
                ICustomPropertyManager cpmCfg = !string.IsNullOrEmpty(cfgName) ? doc.Extension.CustomPropertyManager[cfgName] : null;
                ICustomPropertyManager cpmDef = doc.Extension.CustomPropertyManager[""];
                foreach (string name in propNames)
                {
                    string valOut = "", resOut = "";
                    if (cpmCfg != null)
                    {
                        cpmCfg.Get4(name, false, out valOut, out resOut);
                        if (!string.IsNullOrWhiteSpace(resOut)) return resOut.Trim();
                    }
                    if (cpmDef != null)
                    {
                        valOut = ""; resOut = "";
                        cpmDef.Get4(name, false, out valOut, out resOut);
                        if (!string.IsNullOrWhiteSpace(resOut)) return resOut.Trim();
                    }
                }
            }
            catch { }
            return "";
        }

        private static string GetExcludeReason(string filePath, string baseName, IModelDoc2 partDoc, bool hasCustomFabName)
        {
            try
            {
                if (partDoc.Extension.ToolboxPartType != (int)swToolBoxPartType_e.swNotAToolboxPart)
                    return "Toolbox标准件";
            }
            catch { }

            string lowerPath = (filePath ?? "").ToLowerInvariant();
            if (lowerPath.Contains("\\toolbox\\") || lowerPath.Contains("\\solidworks data\\"))
                return "Toolbox目录标准件";

            string kindProp = ReadAnyCustomProp(partDoc, "", new string[] { "类型", "类别", "来源", "加工类型", "零件类型", "Type" });
            if (!string.IsNullOrEmpty(kindProp) && (kindProp.Contains("标准") || kindProp.Contains("外购") || kindProp.Contains("采购")))
                return "属性标记(" + kindProp + ")";

            if (hasCustomFabName) return "";

            string parentName = "";
            try { parentName = new DirectoryInfo(Path.GetDirectoryName(filePath)).Name; } catch { }

            foreach (string kw in DefaultExcludeKeywords)
            {
                if (baseName.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                    return "文件名匹配(" + kw + ")";
                if (!string.IsNullOrEmpty(parentName) && parentName.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                    return "文件夹匹配(" + kw + ")";
            }
            return "";
        }

        private static bool IsNativeModelingFeature(string ft)
        {
            switch (ft)
            {
                case "Extrusion":
                case "Boss":
                case "ICE":
                case "Cut":
                case "Revolve":
                case "RevCut":
                case "Sweep":
                case "SweepCut":
                case "Loft":
                case "LoftCut":
                case "HoleWzd":
                case "SimpleHole":
                case "SheetMetal":
                case "SMBaseFlange":
                case "FlatPattern":
                case "Shell":
                case "Rib":
                case "Thicken":
                case "ThickenCut":
                case "NetBlend":
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsImportedFeature(string ft)
        {
            switch (ft)
            {
                case "Imported":
                case "Stock":
                case "BaseBody":
                case "Surface-Imported":
                case "DerivedPart":
                case "PartCopy":
                    return true;
                default:
                    return false;
            }
        }

        private static bool MatchesAnyKeyword(string text, string[] keywords)
        {
            foreach (string kw in keywords)
            {
                if (text.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        private static void AddUniqueDia(List<double> list, double diaMM)
        {
            if (diaMM <= 0.1) return;
            foreach (double d in list)
                if (Math.Abs(d - diaMM) < 0.05) return;
            list.Add(diaMM);
        }

        private static Dictionary<string, int> LoadQtyTable(string folderPath)
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            string p = Path.Combine(folderPath, "_数量表.txt");
            if (!File.Exists(p)) return d;
            try
            {
                string[] lines = File.ReadAllLines(p, Encoding.GetEncoding(936));
                foreach (string line in lines)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    string[] parts = line.Split('\t');
                    int q;
                    if (parts.Length >= 2 && int.TryParse(parts[1].Trim(), out q) && q > 0)
                        d[parts[0].Trim()] = q;
                }
            }
            catch { }
            return d;
        }

        private static List<PartItem> SortPartItems(IEnumerable<PartItem> items)
        {
            return items
                .OrderBy(i => CategoryOrder(i.Category))
                .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        private static int CategoryOrder(string cat)
        {
            switch (cat)
            {
                case "钣金加工件": return 1;
                case "机加加工件": return 2;
                case "STEP加工件": return 3;
                case "型材焊件": return 4;
                case "外部导入(待确认)": return 5;
                default: return 6;
            }
        }

        public static string SanitizeFileName(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "未命名";
            char[] bad = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(s.Trim());
            foreach (char c in bad) sb.Replace(c, '_');
            return sb.ToString();
        }

        public static string CsvCell(string s)
        {
            if (s == null) s = "";
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }
    }
}
