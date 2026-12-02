using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace TgsEdit.App.Services
{
    /// <summary>
    /// 现代文件夹选择器（IFileOpenDialog + FOS_PICKFOLDERS）。
    /// 设计稿图 2 的「Open Folder」窗口；比 WinForms FolderBrowserDialog 更接近系统原生选择器。
    /// </summary>
    public static class FolderPicker
    {
        private const uint FOS_PICKFOLDERS = 0x20;
        private const uint FOS_FORCEFILESYSTEM = 0x40;
        private const uint FOS_PATHMUSTEXIST = 0x800;
        private const uint SIGDN_FILESYSPATH = 0x80058000;

        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
        private class FileOpenDialogRcw { }

        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
            void SetFileTypeIndex(uint iFileType);
            void GetFileTypeIndex(out uint piFileType);
            void Advise(IntPtr pfde, out uint pdwCookie);
            void Unadvise(uint dwCookie);
            void SetOptions(uint fos);
            void GetOptions(out uint pfos);
            void SetDefaultFolder(IShellItem psi);
            void SetFolder(IShellItem psi);
            void GetFolder(out IShellItem ppsi);
            void GetCurrentSelection(out IShellItem ppsi);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            void GetResult(out IShellItem ppsi);
            void AddPlace(IShellItem psi, int fdap);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr pFilter);
        }

        [ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOpenDialog : IFileDialog
        {
            void GetResults(out IntPtr ppenum);
            void GetSelectedItems(out IntPtr ppsai);
        }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem ppsi);
            void GetDisplayName(uint sigdnName, out IntPtr ppszName);
            void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            void Compare(IShellItem psi, uint hint, out int piOrder);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        private static extern int SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
            IntPtr pbc,
            [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItem ppv);

        /// <summary>弹出现代文件夹选择器；用户取消返回 false。initialPath 不存在时回退到桌面。</summary>
        public static bool PickFolder(Window owner, string title, string initialPath, out string selected)
        {
            selected = null;
            IFileOpenDialog dialog = null;
            try
            {
                dialog = (IFileOpenDialog)new FileOpenDialogRcw();
                dialog.SetOptions(FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST);
                dialog.SetTitle(title ?? "选择文件夹");

                IShellItem folder;
                string initial = ResolveInitialFolder(initialPath);
                if (!string.IsNullOrEmpty(initial) &&
                    SHCreateItemFromParsingName(initial, IntPtr.Zero, typeof(IShellItem).GUID, out folder) == 0 &&
                    folder != null)
                {
                    dialog.SetFolder(folder);
                    Marshal.ReleaseComObject(folder);
                }

                IntPtr hwnd = owner != null ? new WindowInteropHelper(owner).Handle : IntPtr.Zero;
                int hr = dialog.Show(hwnd);
                if (hr != 0) return false; // 取消（HRESULT_FROM_WIN32(ERROR_CANCELLED)）

                IShellItem result;
                dialog.GetResult(out result);
                if (result == null) return false;
                IntPtr namePtr;
                result.GetDisplayName(SIGDN_FILESYSPATH, out namePtr);
                if (namePtr != IntPtr.Zero)
                {
                    selected = Marshal.PtrToStringUni(namePtr);
                    Marshal.FreeCoTaskMem(namePtr);
                }
                Marshal.ReleaseComObject(result);
                return !string.IsNullOrEmpty(selected) && Directory.Exists(selected);
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                if (dialog != null) Marshal.ReleaseComObject(dialog);
            }
        }

        /// <summary>COM 互操作自检（不弹窗）：创建对话框、设选项/标题/起始目录后释放。</summary>
        public static bool SelfTest(out string error)
        {
            error = null;
            IFileOpenDialog dialog = null;
            try
            {
                dialog = (IFileOpenDialog)new FileOpenDialogRcw();
                dialog.SetOptions(FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST);
                dialog.SetTitle("文件夹选择器自检");
                IShellItem folder;
                string initial = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (!string.IsNullOrEmpty(initial) && Directory.Exists(initial) &&
                    SHCreateItemFromParsingName(initial, IntPtr.Zero, typeof(IShellItem).GUID, out folder) == 0 &&
                    folder != null)
                {
                    dialog.SetFolder(folder);
                    Marshal.ReleaseComObject(folder);
                    if (!VerifyInitialFolder(dialog, initial, out error)) return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + "：" + ex.Message;
                return false;
            }
            finally
            {
                if (dialog != null) Marshal.ReleaseComObject(dialog);
            }
        }

        private static bool VerifyInitialFolder(IFileOpenDialog dialog, string expected, out string error)
        {
            error = null;
            try
            {
                IShellItem current;
                dialog.GetFolder(out current);
                if (current == null) return true;
                IntPtr ptr;
                current.GetDisplayName(SIGDN_FILESYSPATH, out ptr);
                string currentPath = ptr != IntPtr.Zero ? Marshal.PtrToStringUni(ptr) : null;
                if (ptr != IntPtr.Zero) Marshal.FreeCoTaskMem(ptr);
                Marshal.ReleaseComObject(current);
                if (!string.IsNullOrEmpty(currentPath) &&
                    !string.Equals(Path.GetFullPath(currentPath), Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase))
                {
                    error = "SetFolder 未生效：期望 " + expected + "，实际 " + currentPath;
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = "验证 SetFolder 失败：" + ex.Message;
                return false;
            }
        }

        private static string ResolveInitialFolder(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            try
            {
                if (Directory.Exists(path)) return path;
                string parent = Path.GetDirectoryName(path);
                return !string.IsNullOrEmpty(parent) && Directory.Exists(parent) ? parent : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}