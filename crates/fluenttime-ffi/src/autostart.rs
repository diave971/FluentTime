//! 开机自启注册表管理：`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\FluentTime`。
//!
//! MSIX / Microsoft Store 打包环境下严禁写入传统 Run 注册表键，由 C# 壳层通过
//! `Windows.ApplicationModel.StartupTask` 管理。

use std::io;
use std::path::PathBuf;
use std::sync::OnceLock;

use windows_sys::Win32::Foundation::{ERROR_INSUFFICIENT_BUFFER, ERROR_SUCCESS};
use windows_sys::Win32::Storage::Packaging::Appx::GetCurrentPackageFullName;
use windows_sys::Win32::System::Registry::{
    HKEY_CURRENT_USER, REG_SZ, RRF_RT_REG_SZ, RegDeleteKeyValueW, RegGetValueW, RegSetKeyValueW,
};

use crate::pipe_client::wide;

const RUN_KEY: &str = r"Software\Microsoft\Windows\CurrentVersion\Run";
const VALUE_NAME: &str = "FluentTime";
const ERROR_FILE_NOT_FOUND: u32 = 2;

/// 当前进程是否运行在 MSIX（含 Microsoft Store）包身份下。
pub fn is_packaged() -> bool {
    static CACHED: OnceLock<bool> = OnceLock::new();
    *CACHED.get_or_init(|| {
        let mut len: u32 = 0;
        let rc = unsafe { GetCurrentPackageFullName(&mut len, std::ptr::null_mut()) };
        rc == ERROR_INSUFFICIENT_BUFFER || rc == ERROR_SUCCESS
    })
}

/// 与主程序同目录的 `FluentTimeDaemon.exe`。
pub fn daemon_path() -> Option<PathBuf> {
    let exe = std::env::current_exe().ok()?;
    Some(exe.parent()?.join("FluentTimeDaemon.exe"))
}

pub fn is_available() -> bool {
    daemon_path().is_some_and(|p| p.exists())
}

pub fn is_enabled() -> bool {
    if is_packaged() {
        return false;
    }
    let (key, name) = (wide(RUN_KEY), wide(VALUE_NAME));
    let mut size: u32 = 0;
    // SAFETY: 仅查询值是否存在，不传缓冲区
    let status = unsafe {
        RegGetValueW(
            HKEY_CURRENT_USER,
            key.as_ptr(),
            name.as_ptr(),
            RRF_RT_REG_SZ,
            std::ptr::null_mut(),
            std::ptr::null_mut(),
            &mut size,
        )
    };
    status == 0
}

pub fn set(on: bool) -> io::Result<()> {
    if is_packaged() {
        return Err(io::Error::new(
            io::ErrorKind::Unsupported,
            "商店打包版本通过 Windows 启动任务管理开机自启，不写入注册表",
        ));
    }
    let (key, name) = (wide(RUN_KEY), wide(VALUE_NAME));
    let status = if on {
        let path = daemon_path().filter(|p| p.exists()).ok_or_else(|| {
            io::Error::new(io::ErrorKind::NotFound, "未找到同目录 FluentTimeDaemon.exe")
        })?;
        let value = wide(&format!("\"{}\"", path.display()));
        let bytes = u32::try_from(value.len() * 2).map_err(io::Error::other)?;
        // SAFETY: value 是 NUL 结尾 UTF-16
        unsafe {
            RegSetKeyValueW(
                HKEY_CURRENT_USER,
                key.as_ptr(),
                name.as_ptr(),
                REG_SZ,
                value.as_ptr().cast(),
                bytes,
            )
        }
    } else {
        // SAFETY: 字符串均以 NUL 结尾
        let s = unsafe { RegDeleteKeyValueW(HKEY_CURRENT_USER, key.as_ptr(), name.as_ptr()) };
        if s == ERROR_FILE_NOT_FOUND { 0 } else { s }
    };
    if status == 0 {
        Ok(())
    } else {
        Err(io::Error::from_raw_os_error(status as i32))
    }
}
