using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;

namespace COOL_SW_Addin
{
    /// <summary>
    /// Zero-dependency native OpenXML (.xlsx) multi-sheet Excel generator.
    /// Produces clean, styled workbooks compatible with Microsoft Excel, WPS Office, and LibreOffice.
    /// </summary>
    public static class XlsxExporter
    {
        private class CellVal
        {
            public bool IsNumber;
            public bool IsFormula;
            public double NumVal;
            public string StrVal;
            public int StyleIdx;

            public static CellVal Text(string s, int styleIdx = 0)
            {
                return new CellVal { IsNumber = false, IsFormula = false, StrVal = s ?? "", StyleIdx = styleIdx };
            }

            public static CellVal Number(double v, int styleIdx = 0)
            {
                return new CellVal { IsNumber = true, IsFormula = false, NumVal = v, StyleIdx = styleIdx };
            }

            public static CellVal Formula(string formula, double cachedVal, int styleIdx = 0)
            {
                return new CellVal { IsNumber = false, IsFormula = true, StrVal = formula, NumVal = cachedVal, StyleIdx = styleIdx };
            }
        }

        private class SheetSpec
        {
            public string Name;
            public string TitleBanner;
            public string[] Headers;
            public List<CellVal[]> Rows = new List<CellVal[]>();
            public CellVal[] TotalRow;
            public double[] MinWidths;
            public bool EnableAutoFilter = true;
        }

        // Style indices in styles.xml:
        // 0 = Normal text left + thin border
        // 1 = Normal text center + thin border
        // 2 = Number center + thin border
        // 3 = Dark navy header (white bold centered)
        // 4 = Title banner (large bold navy on soft blue)
        // 5 = Zebra text left + thin border
        // 6 = Zebra text center + thin border
        // 7 = Zebra number center + thin border
        // 8 = Total row label (bold warm yellow/slate)
        // 9 = Total row number (bold warm yellow/slate centered)
        // 10 = Accent badge (soft blue bold centered)

        public static string ExportFullProjectBomExcel(ProjectBomResult bom, string savePath)
        {
            if (bom == null) throw new ArgumentNullException("bom");
            var sheets = new List<SheetSpec>();

            string scopeText = bom.OnlyVisible ? "仅可见组件" : "全部组件";
            string bannerInfo = string.Format("项目：{0}  ｜  范围：{1}  ｜  导出时间：{2:yyyy-MM-dd HH:mm}  ｜  共 {3} 种 / {4} 件",
                bom.ProjectName, scopeText, bom.ScanTime, bom.Items.Count, bom.Items.Sum(x => x.Quantity));

            // 1. 项目总览汇总
            sheets.Add(BuildSummarySheet(bom, bannerInfo));

            // 2. 紧固件明细(螺栓螺母垫片) + 3. 紧固件按M规格汇总
            var fasteners = bom.Items.Where(i => i.Category == ProjectBomEngine.CAT_FASTENER).ToList();
            sheets.Add(BuildFastenersSheet("紧固件明细(螺栓螺母)", bannerInfo, fasteners, false));
            sheets.Add(BuildFastenerBySizePivotSheet("紧固件按M规格汇总", bannerInfo, fasteners));

            // 3. 加工件清单(钣金+机加)
            var fabItems = bom.Items.Where(i => i.Category == ProjectBomEngine.CAT_SHEETMETAL || i.Category == ProjectBomEngine.CAT_MACHINED).ToList();
            sheets.Add(BuildFabSheet("加工件清单(钣金+机加)", bannerInfo, fabItems));

            // 4. 气动与传动标准件
            var mechItems = bom.Items.Where(i => i.Category == ProjectBomEngine.CAT_PNEUMATIC || i.Category == ProjectBomEngine.CAT_TRANSMISSION).ToList();
            sheets.Add(BuildStandardPartsSheet("气动与传动标准件", bannerInfo, mechItems));

            // 5. 电气与传感元件
            var elecItems = bom.Items.Where(i => i.Category == ProjectBomEngine.CAT_ELECTRICAL).ToList();
            sheets.Add(BuildStandardPartsSheet("电气与传感元件", bannerInfo, elecItems));

            // 6. 型材与外框结构
            var profItems = bom.Items.Where(i => i.Category == ProjectBomEngine.CAT_PROFILE).ToList();
            sheets.Add(BuildStandardPartsSheet("型材与外框结构", bannerInfo, profItems));

            // 7. 全项目总BOM明细
            sheets.Add(BuildMasterBomSheet("全项目总BOM明细", bannerInfo, bom.Items));

            WriteWorkbook(savePath, sheets);
            return savePath;
        }

        public static string ExportFastenersOnlyExcel(ProjectBomResult bom, string savePath)
        {
            if (bom == null) throw new ArgumentNullException("bom");
            var fasteners = bom.Items.Where(i => i.Category == ProjectBomEngine.CAT_FASTENER).ToList();
            string bannerInfo = string.Format("项目：{0}  ｜  紧固件采购汇总  ｜  共 {1} 种规格 / 总计 {2} 颗(个)  ｜  {3:yyyy-MM-dd HH:mm}",
                bom.ProjectName, fasteners.Count, fasteners.Sum(x => x.Quantity), bom.ScanTime);

            var sheets = new List<SheetSpec>
            {
                BuildFastenersSheet("紧固件采购明细", bannerInfo, fasteners, true),
                BuildFastenerBySizePivotSheet("按M规格汇总统计", bannerInfo, fasteners)
            };

            WriteWorkbook(savePath, sheets);
            return savePath;
        }

        private static SheetSpec BuildSummarySheet(ProjectBomResult bom, string banner)
        {
            var s = new SheetSpec
            {
                Name = "项目总览汇总",
                TitleBanner = banner,
                Headers = new string[] { "序号", "物料大类", "物料种类数(种)", "总数量(件/颗)", "占比(按件数)", "典型内容说明" },
                MinWidths = new double[] { 8, 28, 16, 16, 15, 42 },
                EnableAutoFilter = false
            };

            int totalPieces = Math.Max(1, bom.Items.Sum(x => x.Quantity));
            int idx = 0;
            foreach (string cat in ProjectBomEngine.CategoryOrder)
            {
                var grp = bom.Items.Where(i => i.Category == cat).ToList();
                int kinds = grp.Count;
                int qty = grp.Sum(i => i.Quantity);
                if (kinds == 0) continue;
                idx++;
                bool z = (idx % 2 == 0);
                string samples = string.Join("、", grp.OrderByDescending(x => x.Quantity).Take(4).Select(x =>
                    x.IsFastener && !string.IsNullOrEmpty(x.ThreadSize)
                        ? (x.ThreadSize + (x.LengthMM.HasValue ? "x" + x.LengthText : "") + x.SubType)
                        : x.Name).ToArray());
                double pct = (double)qty / totalPieces * 100.0;

                s.Rows.Add(new CellVal[]
                {
                    CellVal.Number(idx, z ? 7 : 2),
                    CellVal.Text(cat, z ? 5 : 0),
                    CellVal.Number(kinds, z ? 7 : 2),
                    CellVal.Number(qty, z ? 7 : 2),
                    CellVal.Text(pct.ToString("0.0") + "%", z ? 6 : 1),
                    CellVal.Text(samples, z ? 5 : 0)
                });
            }

            if (s.Rows.Count > 0)
            {
                int firstRow = 3;
                int lastRow = 2 + s.Rows.Count;
                s.TotalRow = new CellVal[]
                {
                    CellVal.Text("合计", 8),
                    CellVal.Text("全项目总计", 8),
                    CellVal.Formula(string.Format("SUM(C{0}:C{1})", firstRow, lastRow), bom.Items.Count, 9),
                    CellVal.Formula(string.Format("SUM(D{0}:D{1})", firstRow, lastRow), bom.Items.Sum(x => x.Quantity), 9),
                    CellVal.Text("100.0%", 9),
                    CellVal.Text(bom.VirtualParts.Count > 0 ? ("另含 " + bom.VirtualParts.Count + " 个虚拟件") : "已自动按分类分表整理", 8)
                };
            }

            return s;
        }

        private static SheetSpec BuildFastenersSheet(string sheetName, string banner, List<BomItem> fasteners, bool includeSpareCol)
        {
            var headers = includeSpareCol
                ? new string[] { "序号", "紧固件类型", "标准/型号", "螺纹规格", "长度(mm)", "完整采购规格", "需求数量(颗)", "建议采购(+10%)", "材质/等级", "所属子装配分布", "零件/配置名", "备注" }
                : new string[] { "序号", "紧固件类型", "标准/型号", "螺纹规格", "长度(mm)", "完整规格", "数量(颗/个)", "材质/等级", "所属子装配分布", "零件/配置名", "备注" };

            var minW = includeSpareCol
                ? new double[] { 7, 18, 13, 11, 11, 32, 13, 15, 14, 30, 26, 18 }
                : new double[] { 7, 18, 13, 11, 11, 32, 13, 14, 30, 26, 18 };

            var s = new SheetSpec
            {
                Name = sheetName,
                TitleBanner = banner,
                Headers = headers,
                MinWidths = minW
            };

            int idx = 0;
            foreach (var it in fasteners)
            {
                idx++;
                bool z = (idx % 2 == 0);
                int sL = z ? 5 : 0;
                int sC = z ? 6 : 1;
                int sN = z ? 7 : 2;
                string partAndCfg = string.IsNullOrEmpty(it.ConfigName) || it.ConfigName == "默认"
                    ? it.Name
                    : (it.Name + " [" + it.ConfigName + "]");
                CellVal lenCell = (it.LengthMM.HasValue && it.LengthMM.Value > 0)
                    ? CellVal.Number(it.LengthMM.Value, sN)
                    : CellVal.Text("-", sC);

                if (includeSpareCol)
                {
                    int spareQty = Math.Max(it.Quantity + 2, (int)Math.Ceiling(it.Quantity * 1.10));
                    s.Rows.Add(new CellVal[]
                    {
                        CellVal.Number(idx, sN),
                        CellVal.Text(it.SubType, sL),
                        CellVal.Text(it.StandardOrModel, sC),
                        CellVal.Text(string.IsNullOrEmpty(it.ThreadSize) ? "-" : it.ThreadSize, 10),
                        lenCell,
                        CellVal.Text(it.FullSpec, sL),
                        CellVal.Number(it.Quantity, sN),
                        CellVal.Number(spareQty, sN),
                        CellVal.Text(it.Material, sC),
                        CellVal.Text(it.SubAssemblyUsage, sL),
                        CellVal.Text(partAndCfg, sL),
                        CellVal.Text(it.Note, sL)
                    });
                }
                else
                {
                    s.Rows.Add(new CellVal[]
                    {
                        CellVal.Number(idx, sN),
                        CellVal.Text(it.SubType, sL),
                        CellVal.Text(it.StandardOrModel, sC),
                        CellVal.Text(string.IsNullOrEmpty(it.ThreadSize) ? "-" : it.ThreadSize, 10),
                        lenCell,
                        CellVal.Text(it.FullSpec, sL),
                        CellVal.Number(it.Quantity, sN),
                        CellVal.Text(it.Material, sC),
                        CellVal.Text(it.SubAssemblyUsage, sL),
                        CellVal.Text(partAndCfg, sL),
                        CellVal.Text(it.Note, sL)
                    });
                }
            }

            if (s.Rows.Count > 0)
            {
                int r1 = 3, r2 = 2 + s.Rows.Count;
                int sumQty = fasteners.Sum(x => x.Quantity);
                int sumSpare = fasteners.Sum(x => Math.Max(x.Quantity + 2, (int)Math.Ceiling(x.Quantity * 1.10)));
                if (includeSpareCol)
                {
                    s.TotalRow = new CellVal[]
                    {
                        CellVal.Text("合计", 8),
                        CellVal.Text("共 " + fasteners.Count + " 种紧固件", 8),
                        CellVal.Text("", 8), CellVal.Text("", 8), CellVal.Text("", 8), CellVal.Text("", 8),
                        CellVal.Formula(string.Format("SUM(G{0}:G{1})", r1, r2), sumQty, 9),
                        CellVal.Formula(string.Format("SUM(H{0}:H{1})", r1, r2), sumSpare, 9),
                        CellVal.Text("", 8), CellVal.Text("", 8), CellVal.Text("", 8), CellVal.Text("", 8)
                    };
                }
                else
                {
                    s.TotalRow = new CellVal[]
                    {
                        CellVal.Text("合计", 8),
                        CellVal.Text("共 " + fasteners.Count + " 种紧固件", 8),
                        CellVal.Text("", 8), CellVal.Text("", 8), CellVal.Text("", 8), CellVal.Text("", 8),
                        CellVal.Formula(string.Format("SUM(G{0}:G{1})", r1, r2), sumQty, 9),
                        CellVal.Text("", 8), CellVal.Text("", 8), CellVal.Text("", 8), CellVal.Text("", 8)
                    };
                }
            }

            return s;
        }

        private static SheetSpec BuildFastenerBySizePivotSheet(string sheetName, string banner, List<BomItem> fasteners)
        {
            var s = new SheetSpec
            {
                Name = sheetName,
                TitleBanner = banner,
                Headers = new string[] { "序号", "螺纹规格(M)", "包含长度与类型明细", "规格种数", "总颗数(颗/个)" },
                MinWidths = new double[] { 8, 14, 52, 12, 16 }
            };

            var groups = fasteners
                .GroupBy(f => string.IsNullOrEmpty(f.ThreadSize) ? "未标注M规格" : f.ThreadSize)
                .OrderBy(g => g.First().ThreadSizeNum > 0 ? g.First().ThreadSizeNum : 9999.0)
                .ThenBy(g => g.Key)
                .ToList();

            int idx = 0;
            foreach (var g in groups)
            {
                idx++;
                bool z = (idx % 2 == 0);
                string detail = string.Join("； ", g.Select(x =>
                    (x.LengthMM.HasValue ? ("L" + x.LengthText + " ") : "") + x.SubType + " x" + x.Quantity).ToArray());
                s.Rows.Add(new CellVal[]
                {
                    CellVal.Number(idx, z ? 7 : 2),
                    CellVal.Text(g.Key, 10),
                    CellVal.Text(detail, z ? 5 : 0),
                    CellVal.Number(g.Count(), z ? 7 : 2),
                    CellVal.Number(g.Sum(x => x.Quantity), z ? 7 : 2)
                });
            }

            if (s.Rows.Count > 0)
            {
                int r1 = 3, r2 = 2 + s.Rows.Count;
                s.TotalRow = new CellVal[]
                {
                    CellVal.Text("合计", 8),
                    CellVal.Text("全部规格", 8),
                    CellVal.Text("", 8),
                    CellVal.Formula(string.Format("SUM(D{0}:D{1})", r1, r2), fasteners.Count, 9),
                    CellVal.Formula(string.Format("SUM(E{0}:E{1})", r1, r2), fasteners.Sum(x => x.Quantity), 9)
                };
            }
            return s;
        }

        private static SheetSpec BuildFabSheet(string sheetName, string banner, List<BomItem> items)
        {
            var s = new SheetSpec
            {
                Name = sheetName,
                TitleBanner = banner,
                Headers = new string[] { "序号", "零件名称", "工艺类型", "数量", "材质", "板厚(钣金)", "外形尺寸(mm)", "所属子装配分布", "备注" },
                MinWidths = new double[] { 7, 26, 12, 10, 16, 12, 20, 30, 18 }
            };

            int idx = 0;
            foreach (var it in items)
            {
                idx++;
                bool z = (idx % 2 == 0);
                s.Rows.Add(new CellVal[]
                {
                    CellVal.Number(idx, z ? 7 : 2),
                    CellVal.Text(it.Name, z ? 5 : 0),
                    CellVal.Text(it.IsSheetMetal ? "钣金件" : "机加件", 10),
                    CellVal.Number(it.Quantity, z ? 7 : 2),
                    CellVal.Text(it.Material, z ? 6 : 1),
                    CellVal.Text(it.ThicknessText, z ? 6 : 1),
                    CellVal.Text(it.BBoxStr, z ? 6 : 1),
                    CellVal.Text(it.SubAssemblyUsage, z ? 5 : 0),
                    CellVal.Text(it.Note, z ? 5 : 0)
                });
            }

            if (s.Rows.Count > 0)
            {
                int r1 = 3, r2 = 2 + s.Rows.Count;
                s.TotalRow = new CellVal[]
                {
                    CellVal.Text("合计", 8),
                    CellVal.Text("共 " + items.Count + " 种加工件", 8),
                    CellVal.Text("", 8),
                    CellVal.Formula(string.Format("SUM(D{0}:D{1})", r1, r2), items.Sum(x => x.Quantity), 9),
                    CellVal.Text("", 8), CellVal.Text("", 8), CellVal.Text("", 8), CellVal.Text("", 8), CellVal.Text("", 8)
                };
            }
            return s;
        }

        private static SheetSpec BuildStandardPartsSheet(string sheetName, string banner, List<BomItem> items)
        {
            var s = new SheetSpec
            {
                Name = sheetName,
                TitleBanner = banner,
                Headers = new string[] { "序号", "子分类", "零件/元件名称", "型号/规格", "数量", "外形尺寸(mm)", "所属子装配分布", "备注" },
                MinWidths = new double[] { 7, 16, 28, 24, 10, 20, 30, 16 }
            };

            int idx = 0;
            foreach (var it in items)
            {
                idx++;
                bool z = (idx % 2 == 0);
                s.Rows.Add(new CellVal[]
                {
                    CellVal.Number(idx, z ? 7 : 2),
                    CellVal.Text(it.SubType, z ? 6 : 1),
                    CellVal.Text(it.Name, z ? 5 : 0),
                    CellVal.Text(string.IsNullOrEmpty(it.StandardOrModel) ? it.FullSpec : it.StandardOrModel, z ? 5 : 0),
                    CellVal.Number(it.Quantity, z ? 7 : 2),
                    CellVal.Text(it.BBoxStr, z ? 6 : 1),
                    CellVal.Text(it.SubAssemblyUsage, z ? 5 : 0),
                    CellVal.Text(it.Note, z ? 5 : 0)
                });
            }

            if (s.Rows.Count > 0)
            {
                int r1 = 3, r2 = 2 + s.Rows.Count;
                s.TotalRow = new CellVal[]
                {
                    CellVal.Text("合计", 8),
                    CellVal.Text("共 " + items.Count + " 种", 8),
                    CellVal.Text("", 8), CellVal.Text("", 8),
                    CellVal.Formula(string.Format("SUM(E{0}:E{1})", r1, r2), items.Sum(x => x.Quantity), 9),
                    CellVal.Text("", 8), CellVal.Text("", 8), CellVal.Text("", 8)
                };
            }
            return s;
        }

        private static SheetSpec BuildMasterBomSheet(string sheetName, string banner, List<BomItem> items)
        {
            var s = new SheetSpec
            {
                Name = sheetName,
                TitleBanner = banner,
                Headers = new string[] { "序号", "物料大类", "子类型", "零件名称", "标准/型号", "螺纹规格", "长度(mm)", "数量", "材质", "外形尺寸(mm)", "所属子装配分布", "备注" },
                MinWidths = new double[] { 7, 24, 16, 26, 15, 10, 10, 10, 14, 19, 30, 16 }
            };

            int idx = 0;
            foreach (var it in items)
            {
                idx++;
                bool z = (idx % 2 == 0);
                int sL = z ? 5 : 0, sC = z ? 6 : 1, sN = z ? 7 : 2;
                CellVal lenCell = (it.LengthMM.HasValue && it.LengthMM.Value > 0)
                    ? CellVal.Number(it.LengthMM.Value, sN)
                    : CellVal.Text("", sC);
                s.Rows.Add(new CellVal[]
                {
                    CellVal.Number(idx, sN),
                    CellVal.Text(it.Category, sL),
                    CellVal.Text(it.SubType, sC),
                    CellVal.Text(it.Name, sL),
                    CellVal.Text(it.StandardOrModel, sC),
                    CellVal.Text(it.ThreadSize, sC),
                    lenCell,
                    CellVal.Number(it.Quantity, sN),
                    CellVal.Text(it.Material, sC),
                    CellVal.Text(it.BBoxStr, sC),
                    CellVal.Text(it.SubAssemblyUsage, sL),
                    CellVal.Text(it.Note, sL)
                });
            }

            if (s.Rows.Count > 0)
            {
                int r1 = 3, r2 = 2 + s.Rows.Count;
                s.TotalRow = new CellVal[]
                {
                    CellVal.Text("合计", 8),
                    CellVal.Text("共 " + items.Count + " 种物料", 8),
                    CellVal.Text("", 8), CellVal.Text("", 8), CellVal.Text("", 8), CellVal.Text("", 8), CellVal.Text("", 8),
                    CellVal.Formula(string.Format("SUM(H{0}:H{1})", r1, r2), items.Sum(x => x.Quantity), 9),
                    CellVal.Text("", 8), CellVal.Text("", 8), CellVal.Text("", 8), CellVal.Text("", 8)
                };
            }
            return s;
        }

        // ==================== Low-level OpenXML (.xlsx) Package Writer ====================

        private static void WriteWorkbook(string savePath, List<SheetSpec> sheets)
        {
            string dir = Path.GetDirectoryName(savePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            if (File.Exists(savePath)) File.Delete(savePath);

            // Sanitize Excel sheet names (max 31 chars, no []:*?/\ )
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var sh in sheets)
            {
                string sn = SanitizeSheetName(sh.Name);
                string cand = sn;
                int k = 2;
                while (!usedNames.Add(cand))
                {
                    string suf = "_" + k;
                    cand = sn.Substring(0, Math.Min(sn.Length, 31 - suf.Length)) + suf;
                    k++;
                }
                sh.Name = cand;
            }

            using (var fs = new FileStream(savePath, FileMode.Create, FileAccess.ReadWrite))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, false, Encoding.UTF8))
            {
                WriteZipEntry(zip, "[Content_Types].xml", BuildContentTypesXml(sheets.Count));
                WriteZipEntry(zip, "_rels/.rels", BuildRootRelsXml());
                WriteZipEntry(zip, "xl/workbook.xml", BuildWorkbookXml(sheets));
                WriteZipEntry(zip, "xl/_rels/workbook.xml.rels", BuildWorkbookRelsXml(sheets.Count));
                WriteZipEntry(zip, "xl/styles.xml", BuildStylesXml());

                for (int i = 0; i < sheets.Count; i++)
                {
                    WriteZipEntry(zip, string.Format("xl/worksheets/sheet{0}.xml", i + 1), BuildWorksheetXml(sheets[i]));
                }
            }
        }

        private static void WriteZipEntry(ZipArchive zip, string entryName, string utf8Xml)
        {
            var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
            using (var sw = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
            {
                sw.Write(utf8Xml);
            }
        }

        private static string BuildContentTypesXml(int sheetCount)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">");
            sb.Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>");
            sb.Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>");
            sb.Append("<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>");
            sb.Append("<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
            for (int i = 1; i <= sheetCount; i++)
                sb.AppendFormat("<Override PartName=\"/xl/worksheets/sheet{0}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>", i);
            sb.Append("</Types>");
            return sb.ToString();
        }

        private static string BuildRootRelsXml()
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                 + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                 + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>"
                 + "</Relationships>";
        }

        private static string BuildWorkbookXml(List<SheetSpec> sheets)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">");
            sb.Append("<sheets>");
            for (int i = 0; i < sheets.Count; i++)
            {
                sb.AppendFormat("<sheet name=\"{0}\" sheetId=\"{1}\" r:id=\"rId{1}\"/>", XmlEscapeAttr(sheets[i].Name), i + 1);
            }
            sb.Append("</sheets></workbook>");
            return sb.ToString();
        }

        private static string BuildWorkbookRelsXml(int sheetCount)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
            for (int i = 1; i <= sheetCount; i++)
            {
                sb.AppendFormat("<Relationship Id=\"rId{0}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{0}.xml\"/>", i);
            }
            sb.AppendFormat("<Relationship Id=\"rId{0}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>", sheetCount + 1);
            sb.Append("</Relationships>");
            return sb.ToString();
        }

        private static string BuildStylesXml()
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                + "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">"
                + "<fonts count=\"5\">"
                + "  <font><sz val=\"10\"/><color rgb=\"FF1E293B\"/><name val=\"Microsoft YaHei\"/></font>"                              // 0 normal
                + "  <font><b/><sz val=\"10\"/><color rgb=\"FFFFFFFF\"/><name val=\"Microsoft YaHei\"/></font>"                           // 1 white bold header
                + "  <font><b/><sz val=\"11\"/><color rgb=\"FF183661\"/><name val=\"Microsoft YaHei\"/></font>"                           // 2 title banner
                + "  <font><b/><sz val=\"10\"/><color rgb=\"FF0F172A\"/><name val=\"Microsoft YaHei\"/></font>"                           // 3 total bold
                + "  <font><b/><sz val=\"10\"/><color rgb=\"FF1D4ED8\"/><name val=\"Microsoft YaHei\"/></font>"                           // 4 accent blue bold
                + "</fonts>"
                + "<fills count=\"6\">"
                + "  <fill><patternFill patternType=\"none\"/></fill>"                                                                     // 0
                + "  <fill><patternFill patternType=\"gray125\"/></fill>"                                                                  // 1 required by Excel
                + "  <fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF183661\"/><bgColor indexed=\"64\"/></patternFill></fill>"   // 2 navy header
                + "  <fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFEFF6FF\"/><bgColor indexed=\"64\"/></patternFill></fill>"   // 3 soft blue banner/badge
                + "  <fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFF8FAFC\"/><bgColor indexed=\"64\"/></patternFill></fill>"   // 4 zebra
                + "  <fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFFEF3C7\"/><bgColor indexed=\"64\"/></patternFill></fill>"   // 5 total amber
                + "</fills>"
                + "<borders count=\"2\">"
                + "  <border><left/><right/><top/><bottom/><diagonal/></border>"
                + "  <border>"
                + "    <left style=\"thin\"><color rgb=\"FFCBD5E1\"/></left>"
                + "    <right style=\"thin\"><color rgb=\"FFCBD5E1\"/></right>"
                + "    <top style=\"thin\"><color rgb=\"FFCBD5E1\"/></top>"
                + "    <bottom style=\"thin\"><color rgb=\"FFCBD5E1\"/></bottom>"
                + "    <diagonal/>"
                + "  </border>"
                + "</borders>"
                + "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
                + "<cellXfs count=\"11\">"
                + "  <xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"left\" vertical=\"center\"/></xf>"     // 0
                + "  <xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>"   // 1
                + "  <xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>"   // 2
                + "  <xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>" // 3 header
                + "  <xf numFmtId=\"0\" fontId=\"2\" fillId=\"3\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyAlignment=\"1\"><alignment horizontal=\"left\" vertical=\"center\"/></xf>"       // 4 title banner
                + "  <xf numFmtId=\"0\" fontId=\"0\" fillId=\"4\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"left\" vertical=\"center\"/></xf>"   // 5 zebra L
                + "  <xf numFmtId=\"0\" fontId=\"0\" fillId=\"4\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>" // 6 zebra C
                + "  <xf numFmtId=\"0\" fontId=\"0\" fillId=\"4\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>" // 7 zebra N
                + "  <xf numFmtId=\"0\" fontId=\"3\" fillId=\"5\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>" // 8 total text
                + "  <xf numFmtId=\"0\" fontId=\"3\" fillId=\"5\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>" // 9 total num
                + "  <xf numFmtId=\"0\" fontId=\"4\" fillId=\"3\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>" // 10 accent badge
                + "</cellXfs>"
                + "</styleSheet>";
        }

        private static string BuildWorksheetXml(SheetSpec sheet)
        {
            int colCount = sheet.Headers.Length;
            double[] widths = new double[colCount];
            for (int c = 0; c < colCount; c++)
            {
                double w = DisplayWidth(sheet.Headers[c]) + 4.0;
                if (sheet.MinWidths != null && c < sheet.MinWidths.Length) w = Math.Max(w, sheet.MinWidths[c]);
                widths[c] = w;
            }
            foreach (var row in sheet.Rows)
            {
                for (int c = 0; c < Math.Min(colCount, row.Length); c++)
                {
                    if (!row[c].IsFormula)
                    {
                        string txt = row[c].IsNumber ? row[c].NumVal.ToString("0.##", CultureInfo.InvariantCulture) : (row[c].StrVal ?? "");
                        widths[c] = Math.Max(widths[c], Math.Min(54.0, DisplayWidth(txt) + 3.5));
                    }
                }
            }

            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");

            // Freeze top 2 rows (title banner + table header)
            sb.Append("<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"2\" topLeftCell=\"A3\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>");
            sb.Append("<sheetFormatPr defaultRowHeight=\"21\"/>");

            // Column widths
            sb.Append("<cols>");
            for (int c = 0; c < colCount; c++)
            {
                sb.AppendFormat(CultureInfo.InvariantCulture, "<col min=\"{0}\" max=\"{0}\" width=\"{1:0.0}\" customWidth=\"1\"/>", c + 1, widths[c]);
            }
            sb.Append("</cols>");

            sb.Append("<sheetData>");

            // Row 1: Title Banner (merged across all columns)
            sb.Append("<row r=\"1\" ht=\"28\" customHeight=\"1\">");
            WriteCellXml(sb, 0, 1, CellVal.Text(sheet.TitleBanner, 4));
            sb.Append("</row>");

            // Row 2: Column Headers
            sb.Append("<row r=\"2\" ht=\"25\" customHeight=\"1\">");
            for (int c = 0; c < colCount; c++)
                WriteCellXml(sb, c, 2, CellVal.Text(sheet.Headers[c], 3));
            sb.Append("</row>");

            // Data Rows (starting at Row 3)
            int curRow = 3;
            foreach (var r in sheet.Rows)
            {
                sb.AppendFormat("<row r=\"{0}\" ht=\"21\" customHeight=\"1\">", curRow);
                for (int c = 0; c < Math.Min(colCount, r.Length); c++)
                    WriteCellXml(sb, c, curRow, r[c]);
                sb.Append("</row>");
                curRow++;
            }

            // Total Row
            int dataEndRow = curRow - 1;
            if (sheet.TotalRow != null)
            {
                sb.AppendFormat("<row r=\"{0}\" ht=\"24\" customHeight=\"1\">", curRow);
                for (int c = 0; c < Math.Min(colCount, sheet.TotalRow.Length); c++)
                    WriteCellXml(sb, c, curRow, sheet.TotalRow[c]);
                sb.Append("</row>");
            }

            sb.Append("</sheetData>");

            // AutoFilter on Header Row 2..dataEndRow
            if (sheet.EnableAutoFilter && colCount > 0 && dataEndRow >= 2)
            {
                string lastCol = ColLetter(colCount - 1);
                sb.AppendFormat("<autoFilter ref=\"A2:{0}{1}\"/>", lastCol, Math.Max(2, dataEndRow));
            }

            // Merge Row 1 Title Banner
            if (colCount > 1)
            {
                sb.AppendFormat("<mergeCells count=\"1\"><mergeCell ref=\"A1:{0}1\"/></mergeCells>", ColLetter(colCount - 1));
            }

            sb.Append("</worksheet>");
            return sb.ToString();
        }

        private static void WriteCellXml(StringBuilder sb, int colIdx, int rowNum, CellVal cv)
        {
            string cellRef = ColLetter(colIdx) + rowNum.ToString(CultureInfo.InvariantCulture);
            if (cv.IsFormula)
            {
                sb.AppendFormat(CultureInfo.InvariantCulture, "<c r=\"{0}\" s=\"{1}\"><f>{2}</f><v>{3}</v></c>", cellRef, cv.StyleIdx, XmlEscapeText(cv.StrVal), cv.NumVal);
            }
            else if (cv.IsNumber)
            {
                sb.AppendFormat(CultureInfo.InvariantCulture, "<c r=\"{0}\" s=\"{1}\" t=\"n\"><v>{2}</v></c>", cellRef, cv.StyleIdx, cv.NumVal);
            }
            else
            {
                sb.AppendFormat("<c r=\"{0}\" s=\"{1}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{2}</t></is></c>", cellRef, cv.StyleIdx, XmlEscapeText(cv.StrVal ?? ""));
            }
        }

        private static string ColLetter(int colIdx)
        {
            string s = "";
            int n = colIdx + 1;
            while (n > 0)
            {
                int rem = (n - 1) % 26;
                s = (char)('A' + rem) + s;
                n = (n - 1) / 26;
            }
            return s;
        }

        private static double DisplayWidth(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            double w = 0;
            foreach (char ch in text)
                w += (ch > 127) ? 2.05 : 1.05;
            return w;
        }

        private static string SanitizeSheetName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Sheet";
            string s = name;
            foreach (char bad in new char[] { ':', '\\', '/', '?', '*', '[', ']' })
                s = s.Replace(bad, '_');
            s = s.Trim();
            if (s.Length > 31) s = s.Substring(0, 31);
            return string.IsNullOrEmpty(s) ? "Sheet" : s;
        }

        private static string XmlEscapeAttr(string s)
        {
            return XmlEscapeText(s).Replace("\"", "&quot;").Replace("'", "&apos;");
        }

        private static string XmlEscapeText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char ch in s)
            {
                // Strip illegal XML 1.0 control chars
                if (ch < 0x20 && ch != '\t' && ch != '\n' && ch != '\r') continue;
                switch (ch)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    default: sb.Append(ch); break;
                }
            }
            return sb.ToString();
        }
    }
}
