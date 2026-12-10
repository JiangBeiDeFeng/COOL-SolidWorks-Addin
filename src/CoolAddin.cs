using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SolidWorks.Interop.swpublished;

namespace COOL_SW_Addin
{
    [Guid("C0012026-4A7E-4D8B-9F1A-8E5D3B2C1A01")]
    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.AutoDual)]
    public class CoolAddin : ISwAddin
    {
        private const int CMD_GROUP_ID = 202612;
        private ISldWorks _swApp;
        private int _addinCookie;
        private ICommandManager _cmdMgr;
        private ITaskpaneView _taskpaneView;
        private CoolTaskPaneControl _taskpaneControl;

        public bool ConnectToSW(object ThisSW, int Cookie)
        {
            try
            {
                _swApp = (ISldWorks)ThisSW;
                _addinCookie = Cookie;

                _swApp.SetAddinCallbackInfo2(0, this, _addinCookie);
                _cmdMgr = _swApp.GetCommandManager(_addinCookie);

                CreateTaskPane();
                CreateCommandManagerUI();
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show("COOL 插件初始化失败：\r\n" + ex.Message, "COOL", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        public bool DisconnectFromSW()
        {
            try
            {
                RemoveCommandManagerUI();
                RemoveTaskPane();
            }
            catch { }

            try
            {
                if (_cmdMgr != null) { Marshal.ReleaseComObject(_cmdMgr); _cmdMgr = null; }
                if (_swApp != null) { Marshal.ReleaseComObject(_swApp); _swApp = null; }
            }
            catch { }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            return true;
        }

        private string GetIconsDir()
        {
            string dllDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "";
            return Path.Combine(dllDir, "icons");
        }

        private void CreateTaskPane()
        {
            string iconsDir = GetIconsDir();
            string[] pngList = new string[]
            {
                Path.Combine(iconsDir, "cool_main_20.png"),
                Path.Combine(iconsDir, "cool_main_32.png"),
                Path.Combine(iconsDir, "cool_main_40.png"),
                Path.Combine(iconsDir, "cool_main_64.png"),
                Path.Combine(iconsDir, "cool_main_96.png"),
                Path.Combine(iconsDir, "cool_main_128.png")
            };

            bool allPngExist = true;
            foreach (string p in pngList)
            {
                if (!File.Exists(p)) { allPngExist = false; break; }
            }

            if (allPngExist)
                _taskpaneView = _swApp.CreateTaskpaneView3(pngList, "COOL");

            if (_taskpaneView == null)
            {
                string bmp20 = Path.Combine(iconsDir, "cool_main_20.bmp");
                _taskpaneView = _swApp.CreateTaskpaneView2(File.Exists(bmp20) ? bmp20 : "", "COOL");
            }

            if (_taskpaneView != null)
            {
                _taskpaneControl = new CoolTaskPaneControl(_swApp);
                _taskpaneControl.CreateControl();
                IntPtr hwnd = _taskpaneControl.Handle;
                _taskpaneView.DisplayWindowFromHandlex64(hwnd.ToInt64());
            }
        }

        private void RemoveTaskPane()
        {
            try
            {
                if (_taskpaneControl != null)
                {
                    if (!_taskpaneControl.IsDisposed) _taskpaneControl.Dispose();
                    _taskpaneControl = null;
                }
            }
            catch { }

            try
            {
                if (_taskpaneView != null)
                {
                    _taskpaneView.DeleteView();
                    Marshal.ReleaseComObject(_taskpaneView);
                    _taskpaneView = null;
                }
            }
            catch { }
        }

        private void CreateCommandManagerUI()
        {
            if (_cmdMgr == null) return;
            try
            {
                int cmdErr = 0;
                ICommandGroup cmdGroup = _cmdMgr.CreateCommandGroup2(
                    CMD_GROUP_ID,
                    "COOL",
                    "COOL 加工件智能扫描与全自动出图插件",
                    "COOL 加工件出图工具栏",
                    -1,
                    true,
                    ref cmdErr);

                if (cmdGroup == null) return;

                string iconsDir = GetIconsDir();
                string[] stripList = new string[]
                {
                    Path.Combine(iconsDir, "cool_strip_20.png"),
                    Path.Combine(iconsDir, "cool_strip_32.png"),
                    Path.Combine(iconsDir, "cool_strip_40.png"),
                    Path.Combine(iconsDir, "cool_strip_64.png"),
                    Path.Combine(iconsDir, "cool_strip_96.png"),
                    Path.Combine(iconsDir, "cool_strip_128.png")
                };
                string[] mainList = new string[]
                {
                    Path.Combine(iconsDir, "cool_main_20.png"),
                    Path.Combine(iconsDir, "cool_main_32.png"),
                    Path.Combine(iconsDir, "cool_main_40.png"),
                    Path.Combine(iconsDir, "cool_main_64.png"),
                    Path.Combine(iconsDir, "cool_main_96.png"),
                    Path.Combine(iconsDir, "cool_main_128.png")
                };

                bool hasIcons = true;
                foreach (string p in stripList) if (!File.Exists(p)) { hasIcons = false; break; }
                foreach (string p in mainList) if (!File.Exists(p)) { hasIcons = false; break; }
                if (hasIcons)
                {
                    cmdGroup.IconList = stripList;
                    cmdGroup.MainIconList = mainList;
                }

                int menuTb = (int)(swCommandItemType_e.swMenuItem | swCommandItemType_e.swToolbarItem);
                int idxPane = cmdGroup.AddCommandItem2("打开COOL面板", -1, "打开右侧 COOL 工程出图与BOM检索面板", "打开COOL面板", 0, "ShowCoolPane", "EnableAlways", 0, menuTb);
                int idxScan = cmdGroup.AddCommandItem2("一键扫描总装", -1, "一键扫描当前装配体中的所有钣金与机加加工件", "一键扫描总装", 1, "QuickScanAssembly", "EnableAlways", 1, menuTb);
                int idxBom = cmdGroup.AddCommandItem2("项目BOM检索", -1, "一键检索全项目螺栓/标准件/电气/加工件并导出分类Excel", "项目BOM检索", 1, "QuickScanProjectBom", "EnableAlways", 3, menuTb);
                int idxFold = cmdGroup.AddCommandItem2("文件夹出图", -1, "选择存放 .SLDPRT/.STEP 加工件的文件夹一键批量出图", "文件夹出图", 2, "QuickScanFolder", "EnableAlways", 2, menuTb);

                cmdGroup.HasToolbar = true;
                cmdGroup.HasMenu = true;
                cmdGroup.Activate();

                // Add dedicated CommandManager Tab "COOL" for Part, Assembly, Drawing
                int[] docTypes = new int[]
                {
                    (int)swDocumentTypes_e.swDocPART,
                    (int)swDocumentTypes_e.swDocASSEMBLY,
                    (int)swDocumentTypes_e.swDocDRAWING
                };

                int[] cmdIDs = new int[]
                {
                    cmdGroup.get_CommandID(idxPane),
                    cmdGroup.get_CommandID(idxScan),
                    cmdGroup.get_CommandID(idxBom),
                    cmdGroup.get_CommandID(idxFold)
                };
                int[] textTypes = new int[]
                {
                    (int)swCommandTabButtonTextDisplay_e.swCommandTabButton_TextBelow,
                    (int)swCommandTabButtonTextDisplay_e.swCommandTabButton_TextBelow,
                    (int)swCommandTabButtonTextDisplay_e.swCommandTabButton_TextBelow,
                    (int)swCommandTabButtonTextDisplay_e.swCommandTabButton_TextBelow
                };

                foreach (int dt in docTypes)
                {
                    ICommandTab tab = _cmdMgr.GetCommandTab(dt, "COOL");
                    if (tab == null) tab = _cmdMgr.AddCommandTab(dt, "COOL");
                    if (tab != null)
                    {
                        ICommandTabBox box = tab.AddCommandTabBox();
                        if (box != null) box.AddCommands(cmdIDs, textTypes);
                    }
                }
            }
            catch { }
        }

        private void RemoveCommandManagerUI()
        {
            if (_cmdMgr == null) return;
            try { _cmdMgr.RemoveCommandGroup2(CMD_GROUP_ID, false); } catch { }
        }

        // ==================== SolidWorks COM Callbacks ====================

        public void ShowCoolPane()
        {
            try
            {
                if (_taskpaneView != null) _taskpaneView.ShowView();
            }
            catch { }
        }

        public void QuickScanAssembly()
        {
            try
            {
                if (_taskpaneView != null) _taskpaneView.ShowView();
                if (_taskpaneControl != null) _taskpaneControl.TriggerScanActiveAssembly();
            }
            catch { }
        }

        public void QuickScanFolder()
        {
            try
            {
                if (_taskpaneView != null) _taskpaneView.ShowView();
                if (_taskpaneControl != null) _taskpaneControl.TriggerScanFolder();
            }
            catch { }
        }

        public void QuickScanProjectBom()
        {
            try
            {
                if (_taskpaneView != null) _taskpaneView.ShowView();
                if (_taskpaneControl != null) _taskpaneControl.SwitchToBomTabAndScan();
            }
            catch { }
        }

        public int EnableAlways()
        {
            return 1;
        }

        // ==================== COM Registry Install / Uninstall ====================

        [ComRegisterFunction]
        public static void RegisterFunction(Type t)
        {
            try
            {
                string guid = "{" + t.GUID.ToString().ToUpperInvariant() + "}";
                string addinKeyPath = @"SOFTWARE\SolidWorks\Addins\" + guid;
                using (RegistryKey hk = Registry.LocalMachine.CreateSubKey(addinKeyPath))
                {
                    if (hk != null)
                    {
                        hk.SetValue(null, 1, RegistryValueKind.DWord);
                        hk.SetValue("Title", "COOL");
                        hk.SetValue("Description", "COOL 加工件智能扫描、钣金1:1 DXF、机加STEP与自动标注出图插件");
                    }
                }

                string startupKeyPath = @"Software\SolidWorks\AddInsStartup\" + guid;
                using (RegistryKey hcu = Registry.CurrentUser.CreateSubKey(startupKeyPath))
                {
                    if (hcu != null)
                    {
                        hcu.SetValue(null, 1, RegistryValueKind.DWord);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("COOL RegisterFunction warning: " + ex.Message);
            }
        }

        [ComUnregisterFunction]
        public static void UnregisterFunction(Type t)
        {
            try
            {
                string guid = "{" + t.GUID.ToString().ToUpperInvariant() + "}";
                Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\SolidWorks\Addins\" + guid, false);
                Registry.CurrentUser.DeleteSubKeyTree(@"Software\SolidWorks\AddInsStartup\" + guid, false);
            }
            catch { }
        }
    }
}
