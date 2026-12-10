using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace COOL_SW_Addin
{
    public class BomItem
    {
        public string Category { get; set; }           // 8 standard project categories
        public string SubType { get; set; }            // e.g. 内六角圆柱头螺钉 / 气缸 / 伺服驱动器 / 钣金件
        public string StandardOrModel { get; set; }    // e.g. GB/T 70.1 / MISUMI / SMC / 西门子
        public string Name { get; set; }               // Part display name
        public string ConfigName { get; set; }         // Referenced configuration
        public string ThreadSize { get; set; }         // e.g. M3 / M4 / M5 / M6 / M8
        public double ThreadSizeNum { get; set; }      // Numeric sort key (e.g. 5.0 for M5)
        public double? LengthMM { get; set; }          // Nominal bolt length in mm (null if not applicable)
        public string FullSpec { get; set; }           // e.g. M5x20 内六角圆柱头螺钉 (GB/T 70.1)
        public int Quantity { get; set; }
        public string Material { get; set; }
        public double ThicknessMM { get; set; }
        public string BBoxStr { get; set; }
        public string SubAssemblyUsage { get; set; }   // e.g. 仓储单元(x8)、基础平台(x4)
        public string Note { get; set; }
        public string FilePath { get; set; }
        public string ComponentName { get; set; }      // First instance Component2.Name2 for 3D highlight
        public bool IsFastener { get; set; }
        public bool IsSheetMetal { get; set; }
        public bool IsToolbox { get; set; }

        public Dictionary<string, int> SubAsmCounts { get; set; }

        public string LengthText
        {
            get
            {
                if (!LengthMM.HasValue || LengthMM.Value <= 0) return "";
                double v = LengthMM.Value;
                if (Math.Abs(v - Math.Round(v)) < 0.05) return Math.Round(v).ToString("0");
                return v.ToString("0.#");
            }
        }

        public string ThicknessText
        {
            get
            {
                if (!IsSheetMetal || ThicknessMM <= 0) return "";
                if (Math.Abs(ThicknessMM - Math.Round(ThicknessMM)) < 0.01) return "T" + ThicknessMM.ToString("0");
                return "T" + ThicknessMM.ToString("0.##");
            }
        }

        public BomItem()
        {
            Category = "";
            SubType = "";
            StandardOrModel = "";
            Name = "";
            ConfigName = "";
            ThreadSize = "";
            FullSpec = "";
            Material = "";
            BBoxStr = "";
            SubAssemblyUsage = "";
            Note = "";
            FilePath = "";
            ComponentName = "";
            SubAsmCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public class ProjectBomResult
    {
        public string ProjectName { get; set; }
        public string SourceRootDir { get; set; }
        public string ActiveDocTitle { get; set; }
        public bool OnlyVisible { get; set; }
        public DateTime ScanTime { get; set; }
        public List<BomItem> Items { get; set; }
        public List<string> VirtualParts { get; set; }

        public ProjectBomResult()
        {
            ProjectName = "";
            SourceRootDir = "";
            ActiveDocTitle = "";
            ScanTime = DateTime.Now;
            Items = new List<BomItem>();
            VirtualParts = new List<string>();
        }
    }

    public static class ProjectBomEngine
    {
        public const string CAT_FASTENER = "紧固件(螺栓/螺钉/螺母/垫片)";
        public const string CAT_SHEETMETAL = "钣金加工件";
        public const string CAT_MACHINED = "机加加工件";
        public const string CAT_PROFILE = "型材与外框结构";
        public const string CAT_PNEUMATIC = "气动与液压元件";
        public const string CAT_TRANSMISSION = "传动与机械标准件";
        public const string CAT_ELECTRICAL = "电气与传感元件";
        public const string CAT_OTHER = "其他外购/导入件";

        public static readonly string[] CategoryOrder = new string[]
        {
            CAT_FASTENER,
            CAT_SHEETMETAL,
            CAT_MACHINED,
            CAT_PROFILE,
            CAT_PNEUMATIC,
            CAT_TRANSMISSION,
            CAT_ELECTRICAL,
            CAT_OTHER
        };

        private static readonly double[] StandardBoltLengths = new double[]
        {
            3, 4, 5, 6, 8, 10, 12, 14, 16, 18, 20, 22, 25, 28, 30, 35, 40, 45, 50,
            55, 60, 65, 70, 75, 80, 85, 90, 95, 100, 110, 120, 130, 140, 150, 160, 180, 200
        };

        // Fastener keyword detection
        private static readonly string[] FastenerKeywords = new string[]
        {
            "螺栓","螺钉","螺丝","六角丝","机米","紧定","自攻","吊环","螺柱","牙条","丝杆螺栓",
            "螺母","防松母","法兰母","T型母","滑块母","船型母","弹性母","铆螺母","拉铆",
            "垫圈","平垫","弹垫","垫片","挡圈","卡簧","铆钉","圆柱销","定位销","弹性销","开口销",
            "screw","bolt","nut","washer","rivet","dowel","retaining ring","circlip","stud","fastener",
            "hexagon socket","cap screw","countersunk","button head","set screw","hex nut","lock nut","flat washer","spring washer",
            "gb_70","gb/t 70","gb70","gb_578","gb578","gb_617","gb617","gb_97","gb_93","gb_818","gb_819","din912","din 912","iso4762","iso 4762",
            "fplt","cb3-","cb4-","cb5-","cb6-","cb8-","cb10-","cb12-","scb3-","scb4-","scb5-","scb6-","scb8-","csb3-","csb4-","csb5-","csb6-"
        };

        private static readonly string[] PneumaticKeywords = new string[]
        {
            "气缸","气杆","气爪","手指气缸","滑台气缸","无杆气缸","笔型气缸","薄型气缸","三轴气缸",
            "电磁阀","节流阀","调速阀","减压阀","三联件","油雾器","消声器","消音器","接头","气管","快插",
            "吸盘","真空发生器","缓冲器","油压缓冲","smc","airtac","亚德客","festo","费斯托","ckd","cylinder","pneumatic","valve"
        };

        private static readonly string[] ElectricalKeywords = new string[]
        {
            "plc","伺服","驱动器","变频器","电源","开关电源","断路器","空开","空气开关","继电器","接触器",
            "端子","接线端子","terminal","传感器","光电","接近开关","磁性开关","微动开关","行程开关","限位开关",
            "按钮","急停","指示灯","三色灯","警示灯","蜂鸣器","触摸屏","hmi","工控机","路由器","交换机",
            "风扇","散热风扇","线槽","导轨端子","熔断器","主轴","电主轴","编码器","sensor","switch","relay","breaker","power supply","inverter","servo","siemens","omron","keyence","mitsubishi","schneider","chint"
        };

        private static readonly string[] TransmissionKeywords = new string[]
        {
            "导轨","滑块","线轨","直线轴承","丝杠","滚珠丝杠","梯形丝杠","螺母座","支撑座","模组","滑台",
            "轴承","深沟球","角接触","推力轴承","联轴器","同步带","同步轮","皮带","链条","链轮","齿轮","齿条",
            "电机","步进","减速机","行星减速","谐波","分割器","转盘","机器人","机械臂","夹爪","efort","埃夫特","abb","fanuc","kuka","yaskawa","estun",
            "拖链","坦链","脚轮","福马轮","福马脚轮","脚杯","蹄脚","万向轮","合页","铰链","拉手","把手","门锁","锁扣","搭扣","插销","磁吸","碰珠","角码","角件","端盖","封条","胶条","气弹簧","支撑杆",
            "bearing","rail","guide","slider","coupling","motor","reducer","gear","belt","pulley","drag chain","caster","hinge","handle","latch","robot","gripper","hiwin","thk","misumi","nsk","skf","fsl120"
        };

        private static readonly string[] ProfileKeywords = new string[]
        {
            "铝型材","欧标型材","型材","方通","方管","矩管","角钢","槽钢","网孔板","亚克力","有机玻璃","透明板","视窗",
            "2020","2040","3030","3060","4040","4080","4545","5050","6060","8080","extrusion","profile"
        };

        public static ProjectBomResult ScanActiveProjectBom(ISldWorks swApp, bool onlyVisible, Action<string> onProgress)
        {
            var result = new ProjectBomResult();
            result.OnlyVisible = onlyVisible;
            result.ScanTime = DateTime.Now;

            IModelDoc2 activeDoc = swApp.ActiveDoc as IModelDoc2;
            if (activeDoc == null)
                throw new InvalidOperationException("请先在 SolidWorks 中打开需要检索的装配体（.SLDASM）或零件（.SLDPRT）。");

            int docType = activeDoc.GetType();
            if (docType != (int)swDocumentTypes_e.swDocASSEMBLY && docType != (int)swDocumentTypes_e.swDocPART)
                throw new InvalidOperationException("当前窗口不是装配体或零件，请切换到项目装配体窗口后再检索。");

            string activePath = activeDoc.GetPathName();
            if (string.IsNullOrEmpty(activePath))
                throw new InvalidOperationException("当前文档尚未保存，请先保存文件（Ctrl+S）后再检索。");

            result.ProjectName = Path.GetFileNameWithoutExtension(activePath);
            result.SourceRootDir = Path.GetDirectoryName(activePath);
            result.ActiveDocTitle = activeDoc.GetTitle();

            var openBefore = ScannerEngine.SnapshotOpenDocs(swApp);
            var map = new Dictionary<string, BomItem>(StringComparer.OrdinalIgnoreCase);
            var virtualSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (docType == (int)swDocumentTypes_e.swDocASSEMBLY)
            {
                IAssemblyDoc asm = (IAssemblyDoc)activeDoc;

                // Resolve ONLY visible/non-suppressed lightweight subassemblies so every bolt & part is reachable
                object[] topComps = asm.GetComponents(true) as object[];
                if (topComps != null)
                {
                    foreach (object to in topComps)
                    {
                        ResolveLightweightForBom(activeDoc, asm, to as IComponent2, onlyVisible, onProgress, 0);
                    }
                }
                try { activeDoc.ClearSelection2(true); } catch { }

                // Collect every component along with its top-level subassembly tag
                var entries = new List<Tuple<IComponent2, string>>();
                var seenCompNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                if (topComps != null)
                {
                    foreach (object to in topComps)
                    {
                        IComponent2 tc = to as IComponent2;
                        if (tc == null) continue;
                        string topTag = ExtractCleanCompDisplayName(tc.Name2);
                        CollectBomComponentsRecursive(tc, topTag, onlyVisible, entries, seenCompNames, 0);
                    }
                }

                // Fallback merge from GetComponents(false) in case any pattern/sub-component was missed
                object[] rawComps = asm.GetComponents(false) as object[];
                if (rawComps != null)
                {
                    foreach (object ro in rawComps)
                    {
                        IComponent2 rc = ro as IComponent2;
                        if (rc == null) continue;
                        string rn = "";
                        try { rn = rc.Name2 ?? ""; } catch { }
                        if (!string.IsNullOrEmpty(rn) && seenCompNames.Contains(rn)) continue;
                        if (IsCompSuppressed(rc)) continue;
                        try { if (rc.IsEnvelope() || rc.ExcludeFromBOM) continue; } catch { }
                        string visR;
                        if (onlyVisible && !ScannerEngine.IsComponentTrulyVisible(rc, out visR)) continue;
                        if (!string.IsNullOrEmpty(rn)) seenCompNames.Add(rn);
                        entries.Add(Tuple.Create(rc, ExtractTopSubAsmFromPathName(rn)));
                    }
                }

                int total = entries.Count;
                for (int i = 0; i < total; i++)
                {
                    IComponent2 comp = entries[i].Item1;
                    string topSubAsm = entries[i].Item2;
                    if (comp == null) continue;

                    string cPath = "";
                    string cName = "";
                    string cCfg = "";
                    try { cPath = comp.GetPathName() ?? ""; } catch { }
                    try { cName = comp.Name2 ?? ""; } catch { }
                    try { cCfg = comp.ReferencedConfiguration ?? ""; } catch { }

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
                    BomItem exist;
                    if (map.TryGetValue(key, out exist))
                    {
                        exist.Quantity++;
                        AddSubAsmCount(exist, topSubAsm);
                        continue;
                    }

                    if (onProgress != null && (i % 3 == 0 || i == total - 1))
                        onProgress(string.Format("全项目检索 ({0}/{1}): {2}", i + 1, total, Path.GetFileNameWithoutExtension(cPath)));

                    bool openedHere = false;
                    IModelDoc2 partDoc = null;
                    try { partDoc = comp.GetModelDoc2() as IModelDoc2; } catch { }
                    if (partDoc == null)
                    {
                        partDoc = ScannerEngine.AcquirePartDoc(swApp, cPath, openBefore, out openedHere);
                    }
                    if (partDoc == null) continue;

                    BomItem item = AnalyzePartForBom(partDoc, cPath, cCfg, cName);
                    item.Quantity = 1;
                    AddSubAsmCount(item, topSubAsm);
                    map[key] = item;

                    if (openedHere)
                    {
                        try { swApp.CloseDoc(partDoc.GetTitle()); } catch { }
                    }
                }
            }
            else
            {
                string cfg = "";
                try { cfg = activeDoc.ConfigurationManager.ActiveConfiguration.Name; } catch { }
                BomItem item = AnalyzePartForBom(activeDoc, activePath, cfg, "");
                item.Quantity = 1;
                map[activePath.ToLowerInvariant()] = item;
            }

            // Finalize SubAssemblyUsage strings and sort cleanly
            foreach (var it in map.Values)
            {
                it.SubAssemblyUsage = FormatSubAsmUsage(it.SubAsmCounts);
            }

            result.Items = SortBomItems(map.Values);
            return result;
        }

        public static BomItem AnalyzePartForBom(IModelDoc2 partDoc, string filePath, string cfgName, string compName)
        {
            var item = new BomItem();
            item.FilePath = filePath ?? "";
            item.ConfigName = cfgName ?? "";
            item.ComponentName = compName ?? "";
            item.Name = Path.GetFileNameWithoutExtension(item.FilePath);

            IPartDoc part = partDoc as IPartDoc;
            bool isToolbox = false;
            try
            {
                if (partDoc.Extension.ToolboxPartType != (int)swToolBoxPartType_e.swNotAToolboxPart)
                    isToolbox = true;
            }
            catch { }
            string lowerPath = item.FilePath.ToLowerInvariant();
            if (lowerPath.Contains("\\toolbox\\") || lowerPath.Contains("\\solidworks data\\"))
                isToolbox = true;
            item.IsToolbox = isToolbox;

            // Read metadata custom properties from active config & default
            string propDesc = ScannerEngine.ReadAnyCustomProp(partDoc, cfgName, new string[] { "Description", "描述", "规格", "规格型号", "型号", "代号", "Specification", "PartNo", "标准号", "Standard" });
            string propStd = ScannerEngine.ReadAnyCustomProp(partDoc, cfgName, new string[] { "Standard", "标准", "标准号", "国标", "代号", "品牌", "Brand", "Manufacturer" });
            string propLen = ScannerEngine.ReadAnyCustomProp(partDoc, cfgName, new string[] { "Length", "长度", "公称长度", "L", "螺杆长度" });
            string propSize = ScannerEngine.ReadAnyCustomProp(partDoc, cfgName, new string[] { "Size", "ThreadSize", "螺纹规格", "公称直径", "直径" });
            string propKind = ScannerEngine.ReadAnyCustomProp(partDoc, cfgName, new string[] { "类型", "类别", "分类", "来源", "Type" });

            // Read material
            string mat = "";
            if (part != null)
            {
                try
                {
                    string db = "";
                    mat = part.GetMaterialPropertyName2(cfgName ?? "", out db) ?? "";
                    if (string.IsNullOrWhiteSpace(mat))
                        mat = part.GetMaterialPropertyName2("", out db) ?? "";
                }
                catch { }
            }
            if (string.IsNullOrWhiteSpace(mat))
                mat = ScannerEngine.ReadAnyCustomProp(partDoc, cfgName, new string[] { "材料", "材质", "Material" });
            if (string.IsNullOrWhiteSpace(mat) || mat.Contains("未指定")) mat = "";
            item.Material = mat.Trim();

            // 3D Bounding Box (mm)
            double dx = 0, dy = 0, dz = 0;
            if (part != null)
            {
                try
                {
                    double[] box = part.GetPartBox(true) as double[];
                    if (box != null && box.Length >= 6)
                    {
                        dx = Math.Abs(box[3] - box[0]) * 1000.0;
                        dy = Math.Abs(box[4] - box[1]) * 1000.0;
                        dz = Math.Abs(box[5] - box[2]) * 1000.0;
                        item.BBoxStr = string.Format("{0:0.0}x{1:0.0}x{2:0.0}", dx, dy, dz);
                    }
                }
                catch { }
            }

            // Inspect features: Sheet Metal / Native modeling / Weldment / Imported
            bool isSM = false;
            double thickMM = 0;
            int nativeCnt = 0;
            bool isWeldProf = false;

            if (part != null)
            {
                try
                {
                    object[] bodies = part.GetBodies2((int)swBodyType_e.swSolidBody, true) as object[];
                    if (bodies != null)
                    {
                        foreach (object bo in bodies)
                        {
                            IBody2 b = bo as IBody2;
                            if (b != null && b.IsSheetMetal()) { isSM = true; break; }
                        }
                    }
                }
                catch { }
            }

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
                            if (smData != null && smData.Thickness > 0) thickMM = smData.Thickness * 1000.0;
                        }
                        catch { }
                    }

                    if (ft == "WeldMemberFeat") isWeldProf = true;
                    else if (IsNativeFeatureType(ft)) nativeCnt++;

                    feat = feat.GetNextFeature() as IFeature;
                }
            }
            catch { }

            if (isSM && thickMM <= 0)
            {
                string tProp = ScannerEngine.ReadAnyCustomProp(partDoc, cfgName, new string[] { "钣金厚度", "Sheet Metal Thickness", "板厚", "厚度", "Thickness" });
                double parsed;
                if (double.TryParse(tProp, out parsed) && parsed > 0) thickMM = parsed;
            }
            item.IsSheetMetal = isSM;
            item.ThicknessMM = thickMM;

            string parentDirName = "";
            try { parentDirName = new DirectoryInfo(Path.GetDirectoryName(item.FilePath)).Name; } catch { }

            // Unified classification + Fastener deep parsing
            ClassifyAndEnrichBomItem(item, propDesc, propStd, propSize, propLen, propKind, parentDirName, isSM, isWeldProf, nativeCnt, dx, dy, dz);
            return item;
        }

        public static void ClassifyAndEnrichBomItem(
            BomItem item,
            string propDesc,
            string propStd,
            string propSize,
            string propLen,
            string propKind,
            string parentDirName,
            bool isSM,
            bool isWeldProf,
            int nativeCnt,
            double dx,
            double dy,
            double dz)
        {
            string combined = string.Join(" ", new string[]
            {
                item.Name ?? "",
                item.ConfigName ?? "",
                propDesc ?? "",
                propStd ?? "",
                propSize ?? "",
                propKind ?? ""
            });

            bool hasCustomFabName = (isSM || nativeCnt > 0) && MatchesAny(item.Name, ScannerEngine.CustomFabNameKeywords);

            // 1. FASTENERS (Toolbox OR fastener keyword match OR M?x? pattern without custom-fab structure name)
            bool looksLikeFastener = item.IsToolbox
                || (!hasCustomFabName && MatchesAny(combined, FastenerKeywords))
                || (!hasCustomFabName && !isSM && MatchesFastenerNamePattern(item.Name, item.ConfigName));

            if (looksLikeFastener)
            {
                item.Category = CAT_FASTENER;
                item.IsFastener = true;
                ParseFastenerDetails(item, combined, propDesc, propStd, propSize, propLen, dx, dy, dz);
                return;
            }

            // 2. SHEET METAL FABRICATION
            if (isSM)
            {
                item.Category = CAT_SHEETMETAL;
                item.SubType = "钣金件";
                item.FullSpec = item.ThicknessMM > 0 ? (item.ThicknessText + "  " + item.BBoxStr) : item.BBoxStr;
                return;
            }

            // 3. ELECTRICAL & SENSORS (check before generic transmission/machined)
            if (!hasCustomFabName && (MatchesAny(combined, ElectricalKeywords) || MatchesAny(parentDirName, ElectricalKeywords)))
            {
                item.Category = CAT_ELECTRICAL;
                item.SubType = DetectElectricalSubType(combined);
                item.StandardOrModel = ExtractModelCode(item.Name, item.ConfigName, propStd, propDesc);
                item.FullSpec = BuildNonFastenerSpec(item.StandardOrModel, propDesc, item.BBoxStr);
                return;
            }

            // 4. PNEUMATIC & HYDRAULIC
            if (!hasCustomFabName && (MatchesAny(combined, PneumaticKeywords) || MatchesAny(parentDirName, PneumaticKeywords)))
            {
                item.Category = CAT_PNEUMATIC;
                item.SubType = DetectPneumaticSubType(combined);
                item.StandardOrModel = ExtractModelCode(item.Name, item.ConfigName, propStd, propDesc);
                item.FullSpec = BuildNonFastenerSpec(item.StandardOrModel, propDesc, item.BBoxStr);
                return;
            }

            // 5. TRANSMISSION & MECHANICAL STANDARD PARTS
            if (!hasCustomFabName && (MatchesAny(combined, TransmissionKeywords) || MatchesAny(parentDirName, TransmissionKeywords)))
            {
                item.Category = CAT_TRANSMISSION;
                item.SubType = DetectTransmissionSubType(combined);
                item.StandardOrModel = ExtractModelCode(item.Name, item.ConfigName, propStd, propDesc);
                item.FullSpec = BuildNonFastenerSpec(item.StandardOrModel, propDesc, item.BBoxStr);
                return;
            }

            // 6. PROFILES & FRAME STRUCTURE
            if (isWeldProf || MatchesAny(item.Name, ProfileKeywords))
            {
                item.Category = CAT_PROFILE;
                item.SubType = isWeldProf ? "焊件型材" : DetectProfileSubType(item.Name);
                item.StandardOrModel = ExtractModelCode(item.Name, item.ConfigName, propStd, propDesc);
                item.FullSpec = item.BBoxStr;
                return;
            }

            // 7. MACHINED PARTS (native modeling features and not an imported .step/.stp/.igs filename)
            bool hasImportedExtName = item.Name.EndsWith(".step", StringComparison.OrdinalIgnoreCase)
                || item.Name.EndsWith(".stp", StringComparison.OrdinalIgnoreCase)
                || item.Name.EndsWith(".igs", StringComparison.OrdinalIgnoreCase);

            if (nativeCnt > 0 && !hasImportedExtName)
            {
                item.Category = CAT_MACHINED;
                item.SubType = "机加件";
                item.FullSpec = item.BBoxStr;
                return;
            }

            // 8. OTHER BOUGHT-OUT / IMPORTED PARTS
            item.Category = CAT_OTHER;
            item.SubType = hasImportedExtName ? "外部导入件" : "外购/杂项件";
            item.StandardOrModel = ExtractModelCode(item.Name, item.ConfigName, propStd, propDesc);
            item.FullSpec = BuildNonFastenerSpec(item.StandardOrModel, propDesc, item.BBoxStr);
        }

        public static void ParseFastenerDetails(
            BomItem item,
            string combined,
            string propDesc,
            string propStd,
            string propSize,
            string propLen,
            double dx,
            double dy,
            double dz)
        {
            string low = combined.ToLowerInvariant();

            // A) Fastener SubType & Default Standard
            string subType = "螺栓/螺钉";
            string std = "";
            bool hasLengthDimension = true;

            if (ContainsAny(low, "nut", "螺母", "防松母", "法兰母", "t型母", "滑块母", "船型母", "铆螺母"))
            {
                hasLengthDimension = false;
                if (ContainsAny(low, "t型", "滑块", "船型", "t-nut", "t nut")) { subType = "T型/滑块螺母"; std = "型材螺母"; }
                else if (ContainsAny(low, "法兰", "flange")) { subType = "法兰螺母"; std = "GB/T 6177"; }
                else if (ContainsAny(low, "防松", "尼龙", "lock", "nyloc")) { subType = "尼龙防松螺母"; std = "GB/T 889.1"; }
                else if (ContainsAny(low, "铆螺母", "rivet nut")) { subType = "拉铆螺母"; std = "GB/T 17880"; }
                else { subType = "六角螺母"; std = "GB/T 6170"; }
            }
            else if (ContainsAny(low, "spring washer", "弹垫", "弹簧垫", "lock washer", "gb_93", "gb93", "din127"))
            {
                hasLengthDimension = false;
                subType = "弹簧垫圈"; std = "GB/T 93";
            }
            else if (ContainsAny(low, "washer", "平垫", "垫圈", "垫片", "gb_97", "gb97", "din125"))
            {
                hasLengthDimension = false;
                subType = "平垫圈"; std = "GB/T 97.1";
            }
            else if (ContainsAny(low, "retaining", "circlip", "挡圈", "卡簧"))
            {
                hasLengthDimension = false;
                subType = "挡圈/卡簧"; std = "GB/T 894";
            }
            else if (ContainsAny(low, "dowel", "pin", "圆柱销", "定位销", "弹性销", "开口销"))
            {
                subType = ContainsAny(low, "弹性") ? "弹性圆柱销" : "圆柱定位销";
                std = "GB/T 119.1";
            }
            else if (ContainsAny(low, "countersunk", "flat head", "沉头", "csb", "gb_70.3", "gb70.3", "gb_819", "din7991"))
            {
                subType = ContainsAny(low, "十字", "cross", "gb_819") ? "十字沉头螺钉" : "内六角沉头螺钉";
                std = subType.Contains("十字") ? "GB/T 819" : "GB/T 70.3";
            }
            else if (ContainsAny(low, "button head", "pan head", "盘头", "圆头", "半圆头", "gb_70.2", "gb70.2", "gb_818", "iso7380"))
            {
                subType = ContainsAny(low, "十字", "cross", "gb_818") ? "十字盘头螺钉" : "内六角盘头螺钉";
                std = subType.Contains("十字") ? "GB/T 818" : "GB/T 70.2";
            }
            else if (ContainsAny(low, "set screw", "紧定", "机米", "无头", "gb_77", "gb_78", "gb_79", "gb_80", "din916"))
            {
                subType = "内六角紧定螺钉"; std = "GB/T 77";
            }
            else if (ContainsAny(low, "hexagon socket", "socket head", "cap screw", "内六角", "杯头", "圆柱头", "gb_70.1", "gb70.1", "din912", "iso4762", "cb3-", "cb4-", "cb5-", "cb6-", "cb8-", "cb10-", "cb12-", "scb"))
            {
                subType = "内六角圆柱头螺钉"; std = "GB/T 70.1";
            }
            else if (ContainsAny(low, "hex bolt", "hex head", "外六角", "六角头螺栓", "六角丝", "gb_5782", "gb_5783", "gb5782", "gb5783", "din933", "din931"))
            {
                subType = "外六角螺栓"; std = "GB/T 5783";
            }
            else if (ContainsAny(low, "自攻", "tapping"))
            {
                subType = "自攻螺钉"; std = "GB/T 845";
            }
            else if (ContainsAny(low, "铆钉", "rivet"))
            {
                subType = "抽芯铆钉"; std = "GB/T 12618";
            }
            else if (ContainsAny(low, "吊环", "eye bolt"))
            {
                hasLengthDimension = false;
                subType = "吊环螺栓"; std = "GB/T 825";
            }

            // Override standard if an explicit standard token exists in text (e.g. GB/T 70.1, DIN 912, ISO 4762)
            string explicitStd = ExtractStandardToken(combined);
            if (!string.IsNullOrEmpty(explicitStd)) std = explicitStd;
            else if (!string.IsNullOrWhiteSpace(propStd)) std = propStd.Trim();

            item.SubType = subType;
            item.StandardOrModel = std;

            // B) Extract Thread Size (M?) & Length (mm) from ConfigName -> PropDesc/Size/Len -> Name
            string thread = "";
            double threadNum = 0;
            double? lenMM = null;

            string[] searchOrder = new string[]
            {
                item.ConfigName ?? "",
                (propSize ?? "") + " " + (propLen ?? ""),
                propDesc ?? "",
                item.Name ?? ""
            };

            foreach (string src in searchOrder)
            {
                if (string.IsNullOrWhiteSpace(src)) continue;
                TryParseMetricThreadAndLength(src, ref thread, ref threadNum, ref lenMM);
                if (!string.IsNullOrEmpty(thread) && (lenMM.HasValue || !hasLengthDimension)) break;
            }

            // MISUMI / YHD compact fastener code pattern: CB6-20, CSB4-12, SCB5-16, B4-10, FPLT-S1W...
            if (string.IsNullOrEmpty(thread))
            {
                Match mm = Regex.Match(combined, @"\b(?:CB|CSB|SCB|BSB|BCB|CBE|CSBE|SCBE|HN|SW|PW)(\d+(?:\.\d+)?)(?:[-xX×](\d+(?:\.\d+)?))?", RegexOptions.IgnoreCase);
                if (mm.Success)
                {
                    double dVal;
                    if (double.TryParse(mm.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out dVal) && dVal >= 1.4 && dVal <= 36)
                    {
                        threadNum = dVal;
                        thread = "M" + FormatNum(dVal);
                        if (mm.Groups[2].Success && !lenMM.HasValue)
                        {
                            double lVal;
                            if (double.TryParse(mm.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out lVal) && lVal >= 2 && lVal <= 500)
                                lenMM = lVal;
                        }
                    }
                }
            }

            // Explicit numeric propLen if still missing
            if (hasLengthDimension && !lenMM.HasValue && !string.IsNullOrWhiteSpace(propLen))
            {
                Match lm = Regex.Match(propLen, @"(\d+(?:\.\d+)?)");
                double lVal;
                if (lm.Success && double.TryParse(lm.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out lVal) && lVal >= 2 && lVal <= 500)
                    lenMM = lVal;
            }

            // Pin diameter x length fallback (e.g. Φ4x20 / 4x20 / D6L25)
            if (subType.Contains("销") && string.IsNullOrEmpty(thread))
            {
                Match pm = Regex.Match(combined, @"(?:[ΦØφD]|^|\s)(\d+(?:\.\d+)?)\s*[xX×*L\-]\s*(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
                if (pm.Success)
                {
                    double dVal, lVal;
                    if (double.TryParse(pm.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out dVal) &&
                        double.TryParse(pm.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out lVal))
                    {
                        thread = "Φ" + FormatNum(dVal);
                        threadNum = dVal;
                        lenMM = lVal;
                    }
                }
            }

            // C) 3D Bounding Box fallback deduction when metadata didn't specify M? or L?
            if ((string.IsNullOrEmpty(thread) || (hasLengthDimension && !lenMM.HasValue)) && dx > 0.5 && dy > 0.5 && dz > 0.5)
            {
                double[] dims = new double[] { dx, dy, dz };
                Array.Sort(dims);
                double headDia = (dims[0] + dims[1]) / 2.0;
                double totalLen = dims[2];

                // Only deduce when 2 short dimensions are roughly equal (cylindrical fastener body!)
                if (Math.Abs(dims[1] - dims[0]) <= Math.Max(1.2, headDia * 0.22))
                {
                    bool deducedAny = false;
                    double headH = 0;

                    if (string.IsNullOrEmpty(thread))
                    {
                        double guessedM = GuessMetricFromHeadDia(headDia, subType, out headH);
                        if (guessedM > 0)
                        {
                            threadNum = guessedM;
                            thread = "M" + FormatNum(guessedM);
                            deducedAny = true;
                        }
                    }
                    else
                    {
                        headH = EstimateHeadHeight(threadNum, subType);
                    }

                    if (hasLengthDimension && !lenMM.HasValue && totalLen > 2.5)
                    {
                        double rawL = subType.Contains("沉头") || subType.Contains("紧定") || subType.Contains("销")
                            ? totalLen
                            : Math.Max(2.0, totalLen - headH);
                        lenMM = SnapToStandardLength(rawL);
                        deducedAny = true;
                    }

                    if (deducedAny)
                    {
                        item.Note = string.IsNullOrEmpty(item.Note) ? "规格/长度由3D外形推算" : (item.Note + "; 3D推算");
                    }
                }
            }

            item.ThreadSize = thread;
            item.ThreadSizeNum = threadNum;
            item.LengthMM = hasLengthDimension ? lenMM : null;

            // Build clean full procurement spec
            var specParts = new List<string>();
            if (!string.IsNullOrEmpty(item.ThreadSize))
            {
                if (item.LengthMM.HasValue && item.LengthMM.Value > 0)
                    specParts.Add(item.ThreadSize + "x" + item.LengthText);
                else
                    specParts.Add(item.ThreadSize);
            }
            else if (item.LengthMM.HasValue && item.LengthMM.Value > 0)
            {
                specParts.Add("L=" + item.LengthText + "mm");
            }

            specParts.Add(item.SubType);
            if (!string.IsNullOrEmpty(item.StandardOrModel))
                specParts.Add("(" + item.StandardOrModel + ")");

            item.FullSpec = string.Join(" ", specParts.ToArray());
        }

        private static void TryParseMetricThreadAndLength(string text, ref string thread, ref double threadNum, ref double? lenMM)
        {
            if (string.IsNullOrWhiteSpace(text)) return;

            // Pattern 1: M5x20 / M5 x 20 / M6X25 / M8-1.25x30 / M4×12 / M6*16 / M5-20
            Match m1 = Regex.Match(text, @"(?<![A-Za-z0-9])M(\d+(?:\.\d+)?)(?:\s*[-xX×]\s*(?:0\.\d+|1\.\d+|2(?:\.\d+)?))?\s*[xX×*]\s*(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
            if (m1.Success)
            {
                double dVal, lVal;
                if (double.TryParse(m1.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out dVal) && dVal >= 1.2 && dVal <= 48)
                {
                    if (string.IsNullOrEmpty(thread)) { threadNum = dVal; thread = "M" + FormatNum(dVal); }
                }
                if (double.TryParse(m1.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out lVal) && lVal >= 2 && lVal <= 500)
                {
                    if (!lenMM.HasValue) lenMM = lVal;
                }
                return;
            }

            // Pattern 2: M5-20 or M6_25 (when second number is clearly length >= 3, not thread pitch like 0.8/1.0/1.25)
            Match m2 = Regex.Match(text, @"(?<![A-Za-z0-9])M(\d+(?:\.\d+)?)\s*[-_]\s*(\d+(?:\.\d+)?)(?!\s*[xX×])", RegexOptions.IgnoreCase);
            if (m2.Success)
            {
                double dVal, lVal;
                if (double.TryParse(m2.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out dVal) && dVal >= 1.2 && dVal <= 48)
                {
                    if (string.IsNullOrEmpty(thread)) { threadNum = dVal; thread = "M" + FormatNum(dVal); }
                }
                if (double.TryParse(m2.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out lVal) && lVal >= 3.0 && lVal <= 500)
                {
                    if (!lenMM.HasValue) lenMM = lVal;
                }
                return;
            }

            // Pattern 3: M5 alone (e.g. M5 nut, M6 washer, M4x...)
            Match m3 = Regex.Match(text, @"(?<![A-Za-z0-9])M(\d+(?:\.\d+)?)(?![A-Za-z0-9])", RegexOptions.IgnoreCase);
            if (m3.Success)
            {
                double dVal;
                if (double.TryParse(m3.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out dVal) && dVal >= 1.2 && dVal <= 48)
                {
                    if (string.IsNullOrEmpty(thread)) { threadNum = dVal; thread = "M" + FormatNum(dVal); }
                }
            }

            // Pattern 4: Separate L=20 / L20 / 长20
            if (!lenMM.HasValue)
            {
                Match ml = Regex.Match(text, @"(?:L\s*=?\s*|长度?\s*[:：=]?\s*)(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
                double lVal;
                if (ml.Success && double.TryParse(ml.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out lVal) && lVal >= 2 && lVal <= 500)
                    lenMM = lVal;
            }
        }

        private static double GuessMetricFromHeadDia(double headDia, string subType, out double headH)
        {
            headH = 0;
            // Tightly matched GB/T 70.1 socket head cap screw & hex head tables
            if (subType.Contains("圆柱头") || subType.Contains("内六角") || subType.Contains("螺栓/螺钉"))
            {
                double[,] tbl = new double[,]
                {
                    { 2.0, 3.8, 2.0 },
                    { 2.5, 4.5, 2.5 },
                    { 3.0, 5.5, 3.0 },
                    { 4.0, 7.0, 4.0 },
                    { 5.0, 8.5, 5.0 },
                    { 6.0, 10.0, 6.0 },
                    { 8.0, 13.0, 8.0 },
                    { 10.0, 16.0, 10.0 },
                    { 12.0, 18.0, 12.0 },
                    { 16.0, 24.0, 16.0 }
                };
                for (int i = 0; i < tbl.GetLength(0); i++)
                {
                    if (Math.Abs(headDia - tbl[i, 1]) <= 0.65)
                    {
                        headH = tbl[i, 2];
                        return tbl[i, 0];
                    }
                }
            }
            return 0;
        }

        private static double EstimateHeadHeight(double m, string subType)
        {
            if (m <= 0) return 0;
            if (subType.Contains("沉头") || subType.Contains("紧定") || subType.Contains("销")) return 0;
            if (subType.Contains("外六角")) return m * 0.68;
            if (subType.Contains("盘头")) return m * 0.55;
            return m; // GB/T 70.1 socket head height == M
        }

        private static double SnapToStandardLength(double rawL)
        {
            double best = Math.Round(rawL);
            double minDiff = double.MaxValue;
            foreach (double sl in StandardBoltLengths)
            {
                double d = Math.Abs(rawL - sl);
                if (d < minDiff) { minDiff = d; best = sl; }
            }
            return minDiff <= 1.6 ? best : Math.Round(rawL, 1);
        }

        private static string ExtractStandardToken(string text)
        {
            Match m = Regex.Match(text, @"\b(GB(?:/T)?\s*[\d]+(?:\.[\d]+)?|DIN\s*[\d]+|ISO\s*[\d]+|JIS\s*[A-Z]?\s*[\d]+)\b", RegexOptions.IgnoreCase);
            return m.Success ? Regex.Replace(m.Value.ToUpperInvariant(), @"\s+", " ").Trim() : "";
        }

        private static string ExtractModelCode(string name, string cfg, string propStd, string propDesc)
        {
            if (!string.IsNullOrWhiteSpace(propStd)) return propStd.Trim();
            if (!string.IsNullOrWhiteSpace(cfg) && cfg != "默认" && !cfg.Equals("Default", StringComparison.OrdinalIgnoreCase))
                return cfg.Trim();
            Match m = Regex.Match(name ?? "", @"[A-Za-z]{2,}[-_0-9A-Za-z\.]{2,}");
            if (m.Success) return m.Value;
            return (propDesc ?? "").Trim();
        }

        private static string BuildNonFastenerSpec(string model, string desc, string bbox)
        {
            var list = new List<string>();
            if (!string.IsNullOrWhiteSpace(model)) list.Add(model.Trim());
            if (!string.IsNullOrWhiteSpace(desc) && !desc.Equals(model, StringComparison.OrdinalIgnoreCase)) list.Add(desc.Trim());
            if (list.Count == 0 && !string.IsNullOrWhiteSpace(bbox)) list.Add(bbox);
            return string.Join(" / ", list.ToArray());
        }

        private static string DetectPneumaticSubType(string s)
        {
            string l = s.ToLowerInvariant();
            if (ContainsAny(l, "气爪", "手指")) return "气动手指/气爪";
            if (ContainsAny(l, "气缸", "cylinder", "气杆")) return "气缸";
            if (ContainsAny(l, "电磁阀", "valve", "节流阀", "减压阀")) return "气动阀件";
            if (ContainsAny(l, "接头", "快插", "气管")) return "气管/快插接头";
            if (ContainsAny(l, "吸盘", "真空")) return "真空吸盘/发生器";
            if (ContainsAny(l, "缓冲")) return "油压缓冲器";
            return "气动元件";
        }

        private static string DetectElectricalSubType(string s)
        {
            string l = s.ToLowerInvariant();
            if (ContainsAny(l, "plc", "siemens", "西门子")) return "PLC/控制模块";
            if (ContainsAny(l, "伺服", "驱动器", "servo", "变频器", "inverter")) return "伺服/驱动器";
            if (ContainsAny(l, "电源", "power")) return "开关电源";
            if (ContainsAny(l, "断路器", "空开", "breaker", "继电器", "relay", "接触器")) return "低压配电/继电器";
            if (ContainsAny(l, "端子", "terminal")) return "接线端子";
            if (ContainsAny(l, "传感器", "光电", "接近", "磁性开关", "sensor")) return "传感器/检测开关";
            if (ContainsAny(l, "三色灯", "警示灯", "指示灯", "蜂鸣器")) return "警示灯/指示灯";
            if (ContainsAny(l, "按钮", "急停", "switch")) return "按钮/开关";
            if (ContainsAny(l, "触摸屏", "hmi")) return "触摸屏/HMI";
            if (ContainsAny(l, "主轴")) return "电主轴";
            return "电气元件";
        }

        private static string DetectTransmissionSubType(string s)
        {
            string l = s.ToLowerInvariant();
            if (ContainsAny(l, "机器人", "机械臂", "efort", "robot")) return "工业机器人";
            if (ContainsAny(l, "夹爪", "gripper")) return "夹爪";
            if (ContainsAny(l, "模组", "滑台", "fsl120")) return "直线模组/滑台";
            if (ContainsAny(l, "导轨", "滑块", "线轨", "rail", "guide", "slider")) return "直线导轨/滑块";
            if (ContainsAny(l, "丝杠", "螺母座")) return "滚珠丝杠组件";
            if (ContainsAny(l, "轴承", "bearing")) return "轴承";
            if (ContainsAny(l, "电机", "步进", "motor")) return "电机";
            if (ContainsAny(l, "减速机", "reducer")) return "减速机";
            if (ContainsAny(l, "拖链", "drag chain")) return "坦克拖链";
            if (ContainsAny(l, "脚轮", "福马", "万向轮", "脚杯", "caster")) return "脚轮/脚杯";
            if (ContainsAny(l, "合页", "铰链", "拉手", "把手", "门锁", "锁扣", "磁吸", "碰珠", "hinge", "handle", "latch")) return "机箱五金配件";
            if (ContainsAny(l, "角码", "角件", "端盖")) return "型材连接件";
            if (ContainsAny(l, "联轴器", "同步带", "同步轮", "齿轮", "coupling", "gear", "belt")) return "传动件";
            return "机械标准件";
        }

        private static string DetectProfileSubType(string s)
        {
            string l = s.ToLowerInvariant();
            if (ContainsAny(l, "铝型材", "2020", "3030", "4040", "4080", "6060", "8080", "型材")) return "工业铝型材";
            if (ContainsAny(l, "方通", "方管", "矩管")) return "方通/钢管";
            if (ContainsAny(l, "亚克力", "有机玻璃", "透明", "视窗")) return "亚克力视窗";
            if (ContainsAny(l, "网孔板")) return "网孔板";
            return "结构型材";
        }

        private static bool MatchesFastenerNamePattern(string name, string cfg)
        {
            string s = (name ?? "") + " " + (cfg ?? "");
            // Match e.g. "M5x16", "M4×12" ONLY if name is short/typical fastener pattern (not a big machined bracket)
            if (Regex.IsMatch(s, @"(?<![A-Za-z0-9])M\d+(?:\.\d+)?\s*[xX×*]\s*\d+", RegexOptions.IgnoreCase))
                return true;
            return false;
        }

        private static bool MatchesAny(string text, string[] keywords)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (string kw in keywords)
                if (text.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static bool ContainsAny(string lowerText, params string[] keywords)
        {
            foreach (string kw in keywords)
                if (lowerText.Contains(kw)) return true;
            return false;
        }

        private static string FormatNum(double v)
        {
            if (Math.Abs(v - Math.Round(v)) < 0.01) return Math.Round(v).ToString("0");
            return v.ToString("0.#", CultureInfo.InvariantCulture);
        }

        private static bool IsNativeFeatureType(string ft)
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
                case "Fillet":
                case "Chamfer":
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsCompSuppressed(IComponent2 comp)
        {
            try { return comp.GetSuppression2() == (int)swComponentSuppressionState_e.swComponentSuppressed; }
            catch { try { return comp.IsSuppressed(); } catch { return false; } }
        }

        private static void ResolveLightweightForBom(IModelDoc2 activeDoc, IAssemblyDoc asm, IComponent2 comp, bool onlyVisible, Action<string> onProgress, int depth)
        {
            if (comp == null || depth > 16) return;
            int supp = -1;
            try { supp = comp.GetSuppression2(); } catch { }
            if (supp == (int)swComponentSuppressionState_e.swComponentSuppressed) return;

            if (onlyVisible)
            {
                string r;
                if (!ScannerEngine.IsComponentTrulyVisible(comp, out r)) return;
            }

            string cName = "", cPath = "";
            try { cName = comp.Name2 ?? ""; } catch { }
            try { cPath = comp.GetPathName() ?? ""; } catch { }
            bool isLight = (supp == (int)swComponentSuppressionState_e.swComponentLightweight ||
                            supp == (int)swComponentSuppressionState_e.swComponentFullyLightweight);
            bool modelNull = false;
            try { modelNull = (comp.GetModelDoc2() == null); } catch { }

            if (isLight || (cPath.EndsWith(".sldasm", StringComparison.OrdinalIgnoreCase) && modelNull))
            {
                if (onProgress != null) onProgress("正在还原可见轻化子装配：" + cName);
                try { comp.SetSuppression2((int)swComponentSuppressionState_e.swComponentFullyResolved); } catch { }
                try { supp = comp.GetSuppression2(); } catch { }
                if (supp == (int)swComponentSuppressionState_e.swComponentLightweight ||
                    supp == (int)swComponentSuppressionState_e.swComponentFullyLightweight)
                {
                    try { comp.SetSuppression2((int)swComponentSuppressionState_e.swComponentResolved); } catch { }
                }
            }

            object[] children = null;
            try { children = comp.GetChildren() as object[]; } catch { }
            if (children != null)
            {
                foreach (object ch in children)
                    ResolveLightweightForBom(activeDoc, asm, ch as IComponent2, onlyVisible, onProgress, depth + 1);
            }
        }

        private static void CollectBomComponentsRecursive(
            IComponent2 comp,
            string topSubAsmTag,
            bool onlyVisible,
            List<Tuple<IComponent2, string>> list,
            HashSet<string> seenNames,
            int depth)
        {
            if (comp == null || depth > 24) return;
            if (IsCompSuppressed(comp)) return;
            try { if (comp.IsEnvelope() || comp.ExcludeFromBOM) return; } catch { }
            if (onlyVisible)
            {
                string r;
                if (!ScannerEngine.IsComponentTrulyVisible(comp, out r)) return;
            }

            string cName = "";
            try { cName = comp.Name2 ?? ""; } catch { }
            if (string.IsNullOrEmpty(cName) || seenNames.Add(cName))
            {
                list.Add(Tuple.Create(comp, topSubAsmTag));
            }

            object[] children = null;
            try { children = comp.GetChildren() as object[]; } catch { }
            if (children != null)
            {
                foreach (object ch in children)
                    CollectBomComponentsRecursive(ch as IComponent2, topSubAsmTag, onlyVisible, list, seenNames, depth + 1);
            }
        }

        private static string ExtractCleanCompDisplayName(string compName2)
        {
            if (string.IsNullOrEmpty(compName2)) return "总装顶层";
            string top = compName2.Split('/')[0];
            int dash = top.LastIndexOf('-');
            if (dash > 0)
            {
                int inst;
                if (int.TryParse(top.Substring(dash + 1), out inst))
                    top = top.Substring(0, dash);
            }
            return top;
        }

        private static string ExtractTopSubAsmFromPathName(string compName2)
        {
            if (string.IsNullOrEmpty(compName2) || !compName2.Contains("/")) return "总装顶层";
            return ExtractCleanCompDisplayName(compName2);
        }

        private static void AddSubAsmCount(BomItem item, string subAsm)
        {
            if (string.IsNullOrWhiteSpace(subAsm)) subAsm = "总装顶层";
            int c;
            item.SubAsmCounts.TryGetValue(subAsm, out c);
            item.SubAsmCounts[subAsm] = c + 1;
        }

        private static string FormatSubAsmUsage(Dictionary<string, int> counts)
        {
            if (counts == null || counts.Count == 0) return "";
            var ordered = counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.CurrentCultureIgnoreCase);
            return string.Join("、", ordered.Select(kv => kv.Key + "(x" + kv.Value + ")").ToArray());
        }

        private static List<BomItem> SortBomItems(IEnumerable<BomItem> items)
        {
            return items
                .OrderBy(i => CategoryRank(i.Category))
                .ThenBy(i => i.SubType, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(i => i.ThreadSizeNum > 0 ? i.ThreadSizeNum : 9999.0)
                .ThenBy(i => i.LengthMM.HasValue ? i.LengthMM.Value : 9999.0)
                .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(i => i.ConfigName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        public static int CategoryRank(string cat)
        {
            for (int i = 0; i < CategoryOrder.Length; i++)
                if (CategoryOrder[i] == cat) return i;
            return 99;
        }
    }
}
