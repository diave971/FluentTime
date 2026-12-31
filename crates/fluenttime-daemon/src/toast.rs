//! WinRT Toast：`ToastNotificationManager::CreateToastNotifierWithId("FluentTime.App")` + `XmlDocument`。
//!
//! - 点击 Toast 与按钮统一走协议激活（`fluenttime://...`），由 Windows 唤醒 `FluentTime.exe`。
//! - 遵循纯正 Windows 11 原生通知风格，不嵌入吉祥物插画，由系统自动显示应用图标。
//! - 所有错误仅记录日志，绝不影响后台采集。

use std::path::{Path, PathBuf};

use windows::Data::Xml::Dom::XmlDocument;
use windows::UI::Notifications::{ToastNotification, ToastNotificationManager, ToastNotifier};
use windows::Win32::Foundation::PROPERTYKEY;
use windows::Win32::System::Com::StructuredStorage::PROPVARIANT;
use windows::Win32::System::Com::{
    CLSCTX_INPROC_SERVER, CoCreateInstance, CoTaskMemFree, IPersistFile, STGM_READ,
};
use windows::Win32::System::WinRT::{RO_INIT_MULTITHREADED, RoInitialize};
use windows::Win32::UI::Shell::PropertiesSystem::IPropertyStore;
use windows::Win32::UI::Shell::{
    FOLDERID_CommonPrograms, FOLDERID_Programs, IShellLinkW, KF_FLAG_DEFAULT, SHGetKnownFolderPath,
    ShellLink,
};
use windows::core::{GUID, HSTRING, Interface, PCWSTR};
use windows_sys::Win32::Foundation::{ERROR_INVALID_PARAMETER, ERROR_SUCCESS};
use windows_sys::Win32::System::Registry::{
    HKEY_CURRENT_USER, REG_DWORD, REG_EXPAND_SZ, RegSetKeyValueW,
};

pub const AUMID: &str = "FluentTime.App";
const APP_DISPLAY_NAME: &str = "FluentTime";
const SHORTCUT_FILE_NAME: &str = "FluentTime.lnk";
const SHORTCUT_DESCRIPTION: &str = "查看本机屏幕使用时间与键鼠统计";
const AUMID_REG_KEY: &str = r"Software\Classes\AppUserModelId\FluentTime.App";

/// `System.AppUserModel.ID` (`PKEY_AppUserModel_ID`)。
const PKEY_APP_USER_MODEL_ID: PROPERTYKEY = PROPERTYKEY {
    fmtid: GUID::from_u128(0x9F4C_2855_9F79_4B39_A8D0_E1D4_2DE1_D5F3),
    pid: 5,
};

/// Toast 上的按钮。
pub enum Action {
    /// 协议激活：点了启动 `FluentTime.exe <uri>`
    Protocol { label: String, uri: String },
    /// 系统「关闭」：只收起 Toast
    Dismiss { label: String },
}

pub struct Toast<'a> {
    /// 同类 Toast 用同一个 tag，通知中心里新的替换旧的
    pub tag: &'a str,
    pub title: &'a str,
    pub body: &'a str,
    /// 点 Toast 本身时的 URI
    pub launch: String,
    pub actions: Vec<Action>,
}

#[derive(Default)]
pub struct Toaster {
    notifier: Option<ToastNotifier>,
}

impl Toaster {
    /// 注册当前用户 AUMID 元数据、初始化 WinRT（MTA）并确保开始菜单 AUMID 快捷方式就绪。失败只记日志。
    /// MSIX / 商店打包模式下由包清单自动提供身份与快捷方式，不写入传统注册表或 `.lnk`。
    pub fn init() -> Toaster {
        let packaged = crate::security::is_packaged();
        if !packaged {
            register_aumid();
        }
        if let Err(e) = unsafe { RoInitialize(RO_INIT_MULTITHREADED) } {
            fluenttime_core::log_warn!("RoInitialize：{e}");
        }
        if !packaged {
            ensure_start_menu_shortcut();
        }
        let notifier_res = if packaged {
            ToastNotificationManager::CreateToastNotifier()
        } else {
            ToastNotificationManager::CreateToastNotifierWithId(&HSTRING::from(AUMID))
        };
        let notifier = match notifier_res {
            Ok(n) => Some(n),
            Err(e) => {
                fluenttime_core::log_warn!("创建 ToastNotifier 失败：{e}");
                None
            }
        };
        Toaster { notifier }
    }

    /// 发一条 Toast，成功返回 `true`。
    pub fn show(&self, t: &Toast<'_>) -> bool {
        self.show_with_image(t, None)
    }

    /// 发一条可附带 `appLogoOverride` 本地图标的 Toast（如应用限额提醒附带该应用图标）。
    pub fn show_with_image(&self, t: &Toast<'_>, image: Option<&str>) -> bool {
        let Some(notifier) = &self.notifier else {
            return false;
        };
        let xml = build_xml(t, image);
        let r = (|| -> windows::core::Result<()> {
            let doc = XmlDocument::new()?;
            doc.LoadXml(&HSTRING::from(xml.as_str()))?;
            let toast = ToastNotification::CreateToastNotification(&doc)?;
            toast.SetTag(&HSTRING::from(t.tag))?;
            toast.SetGroup(&HSTRING::from("fluenttime"))?;
            notifier.Show(&toast)
        })();
        match r {
            Ok(()) => true,
            Err(e) => {
                fluenttime_core::log_warn!("发送 Toast 失败（{}）：{e}", t.tag);
                false
            }
        }
    }
}

/// 在 `HKCU\Software\Classes\AppUserModelId\FluentTime.App` 注册通知显示名称与图标。
fn register_aumid() {
    if let Err(code) = set_reg_expand_sz(AUMID_REG_KEY, "DisplayName", APP_DISPLAY_NAME) {
        fluenttime_core::log_warn!(
            "注册通知 AUMID DisplayName 失败：{}",
            std::io::Error::from_raw_os_error(code as i32)
        );
        return;
    }
    if let Err(code) = set_reg_dword(AUMID_REG_KEY, "ShowInSettings", 1) {
        fluenttime_core::log_warn!(
            "注册通知 AUMID ShowInSettings 失败：{}",
            std::io::Error::from_raw_os_error(code as i32)
        );
    }
    let icon = std::env::current_exe()
        .ok()
        .and_then(|exe| exe.parent().and_then(resolve_aumid_icon));
    if let Some(icon_path) = icon {
        if let Err(code) = set_reg_expand_sz(AUMID_REG_KEY, "IconUri", &icon_path) {
            fluenttime_core::log_warn!(
                "注册通知 AUMID IconUri 失败：{}",
                std::io::Error::from_raw_os_error(code as i32)
            );
        }
    } else {
        fluenttime_core::log_warn!("未找到通知图标 Assets\\logo-256.png，跳过 IconUri 注册");
    }
}

/// 确保开始菜单存在绑定 `FluentTime.App` AUMID 的有效快捷方式。
///
/// 非打包桌面应用调用 `ToastNotificationManager::CreateToastNotifierWithId`（免 COM `CustomActivator`）时，
/// Windows 11 依赖 `shell:AppsFolder\FluentTime.App`（由开始菜单 `.lnk` 承载 `PKEY_AppUserModel_ID`）
/// 解析通知顶部的应用名称与图标。若已有指向有效可执行文件且 AUMID 匹配的快捷方式（例如安装包创建的快捷方式），
/// 则保持原样不覆盖，避免开发构建误改正式安装快捷方式。
fn ensure_start_menu_shortcut() {
    let Some(target_exe) = crate::win::sibling_exe("FluentTime.exe").filter(|p| p.is_file()) else {
        return;
    };
    if known_folder_path(&FOLDERID_CommonPrograms)
        .map(|dir| dir.join(SHORTCUT_FILE_NAME))
        .is_some_and(|lnk| is_shortcut_valid(&lnk))
    {
        return;
    }
    let Some(programs_dir) = known_folder_path(&FOLDERID_Programs) else {
        fluenttime_core::log_warn!("获取当前用户开始菜单目录失败，跳过通知快捷方式注册");
        return;
    };
    let lnk_path = programs_dir.join(SHORTCUT_FILE_NAME);
    if is_shortcut_valid(&lnk_path) {
        return;
    }
    if let Err(e) = write_shortcut(&lnk_path, &target_exe) {
        fluenttime_core::log_warn!("创建开始菜单 AUMID 快捷方式失败：{e}");
    } else {
        fluenttime_core::log_info!(
            "已注册开始菜单通知快捷方式：{} -> {}",
            lnk_path.display(),
            target_exe.display()
        );
    }
}

fn known_folder_path(folder_id: &GUID) -> Option<PathBuf> {
    // SAFETY: folder_id 为合法静态 KNOWNFOLDERID；返回的 PWSTR 在读取后通过 CoTaskMemFree 释放。
    let raw = unsafe { SHGetKnownFolderPath(folder_id, KF_FLAG_DEFAULT, None) }.ok()?;
    let path = unsafe { raw.to_string() }.ok().map(PathBuf::from);
    unsafe { CoTaskMemFree(Some(raw.0.cast())) };
    path
}

fn is_shortcut_valid(lnk_path: &Path) -> bool {
    if !lnk_path.is_file() {
        return false;
    }
    read_shortcut_info(lnk_path).is_some_and(|(target, aumid)| {
        aumid.eq_ignore_ascii_case(AUMID) && !target.is_empty() && Path::new(&target).is_file()
    })
}

fn read_shortcut_info(lnk_path: &Path) -> Option<(String, String)> {
    let link: IShellLinkW =
        unsafe { CoCreateInstance(&ShellLink, None, CLSCTX_INPROC_SERVER) }.ok()?;
    let persist: IPersistFile = link.cast().ok()?;
    let lnk_w = crate::win::wide(lnk_path);
    unsafe { persist.Load(PCWSTR(lnk_w.as_ptr()), STGM_READ) }.ok()?;

    let mut target_buf = [0u16; 1024];
    unsafe { link.GetPath(&mut target_buf, std::ptr::null_mut(), 0) }.ok()?;
    let target = crate::win::from_wide(&target_buf);

    let store: IPropertyStore = link.cast().ok()?;
    let pv = unsafe { store.GetValue(&PKEY_APP_USER_MODEL_ID) }.ok()?;
    if pv.is_empty() {
        return None;
    }
    let aumid = pv.to_string();
    if aumid.is_empty() {
        return None;
    }
    Some((target, aumid))
}

fn write_shortcut(lnk_path: &Path, target_exe: &Path) -> windows::core::Result<()> {
    let link: IShellLinkW = unsafe { CoCreateInstance(&ShellLink, None, CLSCTX_INPROC_SERVER) }?;
    let exe_str = normalize_reg_path(target_exe);
    let exe_w = crate::win::wide(&exe_str);
    let desc_w = crate::win::wide(SHORTCUT_DESCRIPTION);
    unsafe {
        link.SetPath(PCWSTR(exe_w.as_ptr()))?;
        if let Some(dir) = target_exe.parent() {
            let dir_w = crate::win::wide(normalize_reg_path(dir));
            link.SetWorkingDirectory(PCWSTR(dir_w.as_ptr()))?;
        }
        link.SetDescription(PCWSTR(desc_w.as_ptr()))?;
        link.SetIconLocation(PCWSTR(exe_w.as_ptr()), 0)?;
    }

    let store: IPropertyStore = link.cast()?;
    let pv = PROPVARIANT::from(AUMID);
    unsafe {
        store.SetValue(&PKEY_APP_USER_MODEL_ID, &pv)?;
        store.Commit()?;
    }

    let persist: IPersistFile = link.cast()?;
    let lnk_w = crate::win::wide(lnk_path);
    unsafe { persist.Save(PCWSTR(lnk_w.as_ptr()), true) }
}

fn resolve_aumid_icon(exe_dir: &Path) -> Option<String> {
    let candidates = [
        exe_dir.join("Assets").join("logo-256.png"),
        exe_dir.join("Assets").join("appicon.ico"),
    ];
    let path = candidates.into_iter().find(|p| p.is_file())?;
    Some(normalize_reg_path(&path))
}

fn normalize_reg_path(path: &Path) -> String {
    let s = path.to_string_lossy();
    s.strip_prefix(r"\\?\").unwrap_or(&s).to_string()
}

fn set_reg_expand_sz(subkey: &str, name: &str, value: &str) -> Result<(), u32> {
    let key_w = crate::win::wide(subkey);
    let name_w = crate::win::wide(name);
    let val_w = crate::win::wide(value);
    let bytes =
        u32::try_from(val_w.len() * size_of::<u16>()).map_err(|_| ERROR_INVALID_PARAMETER)?;
    // SAFETY: key_w、name_w、val_w 均为 NUL 结尾 UTF-16，bytes 为包含 NUL 的字节长度。
    let status = unsafe {
        RegSetKeyValueW(
            HKEY_CURRENT_USER,
            key_w.as_ptr(),
            name_w.as_ptr(),
            REG_EXPAND_SZ,
            val_w.as_ptr().cast(),
            bytes,
        )
    };
    if status == ERROR_SUCCESS {
        Ok(())
    } else {
        Err(status)
    }
}

fn set_reg_dword(subkey: &str, name: &str, value: u32) -> Result<(), u32> {
    let key_w = crate::win::wide(subkey);
    let name_w = crate::win::wide(name);
    // SAFETY: key_w、name_w 均为 NUL 结尾 UTF-16，value 为 4 字节 DWORD。
    let status = unsafe {
        RegSetKeyValueW(
            HKEY_CURRENT_USER,
            key_w.as_ptr(),
            name_w.as_ptr(),
            REG_DWORD,
            (&raw const value).cast(),
            size_of::<u32>() as u32,
        )
    };
    if status == ERROR_SUCCESS {
        Ok(())
    } else {
        Err(status)
    }
}

fn esc(s: &str) -> String {
    let mut o = String::with_capacity(s.len() + 8);
    for c in s.chars() {
        match c {
            '&' => o.push_str("&amp;"),
            '<' => o.push_str("&lt;"),
            '>' => o.push_str("&gt;"),
            '"' => o.push_str("&quot;"),
            '\'' => o.push_str("&apos;"),
            c if (c as u32) < 0x20 && c != '\n' && c != '\t' => {}
            c => o.push(c),
        }
    }
    o
}

/// Toast XML（ToastGeneric：标题 + 最多两行正文 + 按钮）。
pub fn build_xml(t: &Toast<'_>, image: Option<&str>) -> String {
    let mut lines = t.body.lines().map(str::trim).filter(|l| !l.is_empty());
    let first = lines.next();
    let rest: Vec<&str> = lines.collect();
    let mut x = format!(
        r#"<toast launch="{}" activationType="protocol"><visual><binding template="ToastGeneric"><text>{}</text>"#,
        esc(&t.launch),
        esc(t.title)
    );
    if let Some(l) = first {
        x += &format!("<text>{}</text>", esc(l));
    }
    if !rest.is_empty() {
        x += &format!("<text>{}</text>", esc(&rest.join(" · ")));
    }
    if let Some(p) = image {
        x += &format!(
            r#"<image placement="appLogoOverride" src="file:///{}"/>"#,
            esc(&p.replace('\\', "/"))
        );
    }
    x += "</binding></visual>";
    if !t.actions.is_empty() {
        x += "<actions>";
        for a in t.actions.iter().take(5) {
            x += &match a {
                Action::Protocol { label, uri } => format!(
                    r#"<action content="{}" activationType="protocol" arguments="{}"/>"#,
                    esc(label),
                    esc(uri)
                ),
                Action::Dismiss { label } => format!(
                    r#"<action content="{}" activationType="system" arguments="dismiss"/>"#,
                    esc(label)
                ),
            };
        }
        x += "</actions>";
    }
    x += "</toast>";
    x
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn xml_escapes_and_lists_actions() {
        let t = Toast {
            tag: "sedentary",
            title: "久坐提醒 <测试>",
            body: "第一行 & 更多\n第二行\n第三行",
            launch: "fluenttime://open/home".into(),
            actions: vec![
                Action::Protocol {
                    label: "稍后提醒".into(),
                    uri: "fluenttime://snooze/sedentary?minutes=10&x=1".into(),
                },
                Action::Dismiss {
                    label: "知道了".into(),
                },
            ],
        };
        let x = build_xml(&t, None);
        assert!(
            x.starts_with(r#"<toast launch="fluenttime://open/home" activationType="protocol">"#)
        );
        assert!(x.contains("<text>久坐提醒 &lt;测试&gt;</text>"));
        assert!(x.contains("<text>第一行 &amp; 更多</text><text>第二行 · 第三行</text>"));
        assert!(x.contains(r#"arguments="fluenttime://snooze/sedentary?minutes=10&amp;x=1""#));
        assert!(x.contains(r#"activationType="system" arguments="dismiss""#));
        assert!(x.ends_with("</actions></toast>"));
    }

    #[test]
    fn resolve_aumid_icon_prefers_png_and_falls_back_to_ico() {
        let base =
            std::env::temp_dir().join(format!("fluenttime-aumid-icon-test-{}", std::process::id()));
        let assets = base.join("Assets");
        let _ = std::fs::remove_dir_all(&base);
        std::fs::create_dir_all(&assets).unwrap();

        assert_eq!(resolve_aumid_icon(&base), None);

        let ico = assets.join("appicon.ico");
        std::fs::write(&ico, b"ico").unwrap();
        assert_eq!(resolve_aumid_icon(&base), Some(normalize_reg_path(&ico)));

        let png = assets.join("logo-256.png");
        std::fs::write(&png, b"png").unwrap();
        assert_eq!(resolve_aumid_icon(&base), Some(normalize_reg_path(&png)));

        assert_eq!(
            normalize_reg_path(Path::new(r"\\?\C:\FluentTime\Assets\logo-256.png")),
            r"C:\FluentTime\Assets\logo-256.png"
        );

        let _ = std::fs::remove_dir_all(&base);
    }

    #[test]
    fn shortcut_roundtrip_writes_aumid_and_detects_stale_target() {
        let _ = unsafe { RoInitialize(RO_INIT_MULTITHREADED) };
        let base =
            std::env::temp_dir().join(format!("fluenttime-shortcut-test-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&base);
        std::fs::create_dir_all(&base).unwrap();

        let fake_exe = base.join("FluentTime.exe");
        let lnk = base.join(SHORTCUT_FILE_NAME);
        std::fs::write(&fake_exe, b"stub").unwrap();

        assert!(!is_shortcut_valid(&lnk));
        write_shortcut(&lnk, &fake_exe).unwrap();
        assert!(is_shortcut_valid(&lnk));

        let (target, aumid) = read_shortcut_info(&lnk).unwrap();
        assert_eq!(aumid, AUMID);
        let actual = std::fs::canonicalize(&target).unwrap();
        let expected = std::fs::canonicalize(&fake_exe).unwrap();
        assert!(
            normalize_reg_path(&actual).eq_ignore_ascii_case(&normalize_reg_path(&expected)),
            "expected {}, got {}",
            expected.display(),
            actual.display()
        );

        // 目标文件移除后，应判定为失效快捷方式以便下次启动自动修复
        std::fs::remove_file(&fake_exe).unwrap();
        assert!(!is_shortcut_valid(&lnk));

        let _ = std::fs::remove_dir_all(&base);
    }
}
