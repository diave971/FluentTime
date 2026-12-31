//! 进程提权状态检测、跨完整性级别的内核对象安全描述符，以及以管理员身份重启。
//!
//! 如果用户选择以管理员身份运行 FluentTimeDaemon，命名管道和单实例 Mutex 需要显式把安全描述符设为
//! 「当前用户可访问 + Medium 完整性标签」，这样标准权限的 `FluentTime.exe` 和 `--quit` 仍能正常通信。

use std::ffi::c_void;
use std::io;
use std::path::Path;
use std::sync::OnceLock;

use windows_sys::Win32::Foundation::{
    ERROR_INSUFFICIENT_BUFFER, ERROR_SUCCESS, FALSE, HANDLE, HWND, LocalFree,
};
use windows_sys::Win32::Security::{
    GetTokenInformation, SECURITY_ATTRIBUTES, TOKEN_ELEVATION, TOKEN_LINKED_TOKEN, TOKEN_QUERY,
    TOKEN_USER, TokenElevation, TokenLinkedToken, TokenUser,
};
use windows_sys::Win32::Storage::Packaging::Appx::GetCurrentPackageFullName;
use windows_sys::Win32::System::Threading::{
    CreateProcessWithTokenW, GetCurrentProcess, OpenProcessToken, PROCESS_INFORMATION, STARTUPINFOW,
};
use windows_sys::Win32::UI::Shell::ShellExecuteW;
use windows_sys::Win32::UI::WindowsAndMessaging::SW_SHOWNORMAL;

use crate::win::{OwnedHandle, from_wide, wide};

const SDDL_REVISION_1: u32 = 1;

#[link(name = "advapi32")]
unsafe extern "system" {
    fn ConvertSidToStringSidW(sid: *mut c_void, string_sid: *mut *mut u16) -> i32;
    fn ConvertStringSecurityDescriptorToSecurityDescriptorW(
        string_security_descriptor: *const u16,
        string_sd_revision: u32,
        security_descriptor: *mut *mut c_void,
        security_descriptor_size: *mut u32,
    ) -> i32;
}

/// 当前进程是否运行在 MSIX（含 Microsoft Store）包身份下。
pub fn is_packaged() -> bool {
    static CACHED: OnceLock<bool> = OnceLock::new();
    *CACHED.get_or_init(|| {
        let mut len: u32 = 0;
        let rc = unsafe { GetCurrentPackageFullName(&mut len, std::ptr::null_mut()) };
        rc == ERROR_INSUFFICIENT_BUFFER || rc == ERROR_SUCCESS
    })
}

/// 当前 daemon 是否以管理员（提权）身份运行。
pub fn is_elevated() -> bool {
    let Some(token) = current_process_token() else {
        return false;
    };
    let mut elev = TOKEN_ELEVATION { TokenIsElevated: 0 };
    let mut len = 0u32;
    let ok = unsafe {
        GetTokenInformation(
            token.0,
            TokenElevation,
            (&raw mut elev).cast(),
            size_of::<TOKEN_ELEVATION>() as u32,
            &mut len,
        )
    };
    ok != 0 && elev.TokenIsElevated != 0
}

fn current_process_token() -> Option<OwnedHandle> {
    let mut token: HANDLE = std::ptr::null_mut();
    let ok = unsafe { OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &mut token) };
    let h = OwnedHandle(token);
    (ok != 0 && h.is_valid()).then_some(h)
}

pub fn current_user_sid() -> Option<String> {
    let token = current_process_token()?;
    let mut len = 0u32;
    unsafe { GetTokenInformation(token.0, TokenUser, std::ptr::null_mut(), 0, &mut len) };
    if len == 0 {
        return None;
    }
    let mut buf = vec![0usize; (len as usize).div_ceil(size_of::<usize>())];
    let ok =
        unsafe { GetTokenInformation(token.0, TokenUser, buf.as_mut_ptr().cast(), len, &mut len) };
    if ok == 0 {
        return None;
    }
    // SAFETY: GetTokenInformation(TokenUser) 在缓冲区开头写入 TOKEN_USER。
    let sid = unsafe { (*(buf.as_ptr().cast::<TOKEN_USER>())).User.Sid };
    if sid.is_null() {
        return None;
    }
    let mut str_ptr: *mut u16 = std::ptr::null_mut();
    if unsafe { ConvertSidToStringSidW(sid, &mut str_ptr) } == 0 || str_ptr.is_null() {
        return None;
    }
    // SAFETY: ConvertSidToStringSidW 返回以 NUL 结尾的 UTF-16 字符串，用 LocalFree 释放。
    let s = unsafe {
        let mut n = 0usize;
        while *str_ptr.add(n) != 0 {
            n += 1;
        }
        let s = from_wide(std::slice::from_raw_parts(str_ptr, n));
        LocalFree(str_ptr.cast());
        s
    };
    (!s.is_empty()).then_some(s)
}

/// 持有通过 `ConvertStringSecurityDescriptorToSecurityDescriptorW` 分配的安全描述符。
pub struct SecurityAttrs {
    sd: *mut c_void,
    sa: SECURITY_ATTRIBUTES,
}

impl SecurityAttrs {
    fn from_sddl(sddl: &str) -> Option<Self> {
        let wide_sddl = wide(sddl);
        let mut sd: *mut c_void = std::ptr::null_mut();
        let ok = unsafe {
            ConvertStringSecurityDescriptorToSecurityDescriptorW(
                wide_sddl.as_ptr(),
                SDDL_REVISION_1,
                &mut sd,
                std::ptr::null_mut(),
            )
        };
        if ok == 0 || sd.is_null() {
            return None;
        }
        let sa = SECURITY_ATTRIBUTES {
            nLength: size_of::<SECURITY_ATTRIBUTES>() as u32,
            lpSecurityDescriptor: sd,
            bInheritHandle: FALSE,
        };
        Some(SecurityAttrs { sd, sa })
    }

    /// 仅允许 SYSTEM、管理员组及当前用户访问（Owner-Only DACL，适用于非提权进程）。
    pub fn current_user_only() -> Option<Self> {
        let sid = current_user_sid()?;
        Self::from_sddl(&format!("D:(A;;GA;;;SY)(A;;GA;;;BA)(A;;GA;;;{sid})"))
    }

    /// 允许 SYSTEM、管理员组及当前用户完全访问，并将强制完整性标签设为 Medium，
    /// 使标准权限的 `FluentTime.exe` / `FluentTimeDaemon.exe --quit` 能与提权后台通信，同时拦截其他用户和低完整性沙箱。
    pub fn current_user_medium() -> Option<Self> {
        let sid = current_user_sid()?;
        Self::from_sddl(&format!(
            "D:(A;;GA;;;SY)(A;;GA;;;BA)(A;;GA;;;{sid})S:(ML;;NW;;;ME)"
        ))
    }

    /// 按当前进程提权状态返回对应安全描述符：提权附加 Medium 完整性标签，非提权使用 Owner-Only DACL。
    pub fn for_current_process() -> Option<Self> {
        if is_elevated() {
            Self::current_user_medium()
        } else {
            Self::current_user_only()
        }
    }

    pub fn as_ptr(&self) -> *const SECURITY_ATTRIBUTES {
        &self.sa
    }
}

impl Drop for SecurityAttrs {
    fn drop(&mut self) {
        if !self.sd.is_null() {
            unsafe { LocalFree(self.sd) };
        }
    }
}

/// 通过 UAC（`runas`）启动新的提权实例（带 `--replace` 自动接替当前实例）。
/// 如果用户在 UAC 弹窗点取消，返回 `false`，当前实例不受影响。
pub fn relaunch_elevated(hwnd: HWND) -> bool {
    let Ok(exe) = std::env::current_exe() else {
        return false;
    };
    let verb = wide("runas");
    let file = wide(exe);
    let Some(sid) = current_user_sid() else {
        return false;
    };
    let params = wide(format!("--replace {sid}"));
    let ret = unsafe {
        ShellExecuteW(
            hwnd,
            verb.as_ptr(),
            file.as_ptr(),
            params.as_ptr(),
            std::ptr::null(),
            SW_SHOWNORMAL,
        )
    };
    ret as usize > 32
}

/// 按 Windows `CommandLineToArgvW` 规则转义单个命令行参数。
fn quote_windows_arg(arg: &str, force_quote: bool) -> String {
    let needs_quote = force_quote
        || arg.is_empty()
        || arg
            .chars()
            .any(|c| matches!(c, ' ' | '\t' | '\n' | '\r' | '"'));
    if !needs_quote {
        return arg.to_string();
    }
    let mut out = String::with_capacity(arg.len() + 2);
    out.push('"');
    let mut backslashes = 0usize;
    for ch in arg.chars() {
        match ch {
            '\\' => backslashes += 1,
            '"' => {
                for _ in 0..(backslashes * 2 + 1) {
                    out.push('\\');
                }
                out.push('"');
                backslashes = 0;
            }
            _ => {
                for _ in 0..backslashes {
                    out.push('\\');
                }
                backslashes = 0;
                out.push(ch);
            }
        }
    }
    for _ in 0..(backslashes * 2) {
        out.push('\\');
    }
    out.push('"');
    out
}

/// 构造传给 `CreateProcessWithTokenW` 的安全 Windows 命令行字符串。
fn format_windows_command_line(program: &Path, args: &[&str]) -> String {
    let mut cmd = quote_windows_arg(&program.to_string_lossy(), true);
    for arg in args {
        cmd.push(' ');
        cmd.push_str(&quote_windows_arg(arg, false));
    }
    cmd
}

/// 仅后台需要管理员权限。界面与仪式卡片使用同一用户的普通令牌。
pub fn spawn_ui(exe: &Path, args: &[&str]) -> io::Result<()> {
    if !is_elevated() {
        return std::process::Command::new(exe)
            .args(args)
            .spawn()
            .map(|_| ());
    }

    let token = current_process_token().ok_or_else(io::Error::last_os_error)?;
    let mut linked = TOKEN_LINKED_TOKEN::default();
    let mut len = 0;
    if unsafe {
        GetTokenInformation(
            token.0,
            TokenLinkedToken,
            (&raw mut linked).cast(),
            size_of::<TOKEN_LINKED_TOKEN>() as u32,
            &mut len,
        )
    } == 0
    {
        return Err(io::Error::last_os_error());
    }
    let limited = OwnedHandle(linked.LinkedToken);
    let startup = STARTUPINFOW {
        cb: size_of::<STARTUPINFOW>() as u32,
        ..Default::default()
    };
    let mut child = PROCESS_INFORMATION::default();
    let mut command = wide(format_windows_command_line(exe, args));
    if unsafe {
        CreateProcessWithTokenW(
            limited.0,
            0,
            wide(exe).as_ptr(),
            command.as_mut_ptr(),
            0,
            std::ptr::null(),
            std::ptr::null(),
            &startup,
            &mut child,
        )
    } == 0
    {
        return Err(io::Error::last_os_error());
    }
    drop(OwnedHandle(child.hThread));
    drop(OwnedHandle(child.hProcess));
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn builds_owner_only_and_medium_security_attrs_for_current_user() {
        let sid = current_user_sid().expect("能取到当前用户 SID");
        assert!(sid.starts_with("S-1-"));
        let owner_only = SecurityAttrs::current_user_only().expect("能生成 Owner-Only 安全描述符");
        assert!(!owner_only.as_ptr().is_null());
        let medium = SecurityAttrs::current_user_medium().expect("能生成跨完整性安全描述符");
        assert!(!medium.as_ptr().is_null());
        let auto = SecurityAttrs::for_current_process().expect("按当前提权状态生成安全描述符");
        assert!(!auto.as_ptr().is_null());
    }

    #[test]
    fn windows_command_line_quotes_spaces_quotes_and_trailing_backslashes() {
        let exe = Path::new(r"C:\Program Files\FluentTime\FluentTime.exe");
        assert_eq!(
            format_windows_command_line(exe, &[]),
            r#""C:\Program Files\FluentTime\FluentTime.exe""#
        );
        assert_eq!(
            format_windows_command_line(
                exe,
                &[
                    "--uri",
                    "fluenttime://open/screen?q=hello world",
                    "",
                    r#"a\"b"#,
                    r"C:\Data Dir\"
                ]
            ),
            r#""C:\Program Files\FluentTime\FluentTime.exe" --uri "fluenttime://open/screen?q=hello world" "" "a\\\"b" "C:\Data Dir\\""#
        );
    }
}
