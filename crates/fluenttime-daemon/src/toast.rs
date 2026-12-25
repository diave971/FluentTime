//! WinRT Toast：`ToastNotificationManager::CreateToastNotifierWithId("FluentTime.App")` + `XmlDocument`。
//!
//! - 点击 Toast 与按钮统一走协议激活（`fluenttime://...`），由 Windows 唤醒 `FluentTime.exe`。
//! - 遵循纯正 Windows 11 原生通知风格，不嵌入吉祥物插画，由系统自动显示应用图标。
//! - 所有错误仅记录日志，绝不影响后台采集。

use windows::Data::Xml::Dom::XmlDocument;
use windows::UI::Notifications::{ToastNotification, ToastNotificationManager, ToastNotifier};
use windows::Win32::System::WinRT::{RO_INIT_MULTITHREADED, RoInitialize};
use windows::core::HSTRING;

pub const AUMID: &str = "FluentTime.App";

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
    /// 初始化 WinRT（MTA）。失败只记日志。
    pub fn init() -> Toaster {
        if let Err(e) = unsafe { RoInitialize(RO_INIT_MULTITHREADED) } {
            fluenttime_core::log_warn!("RoInitialize：{e}");
        }
        let notifier =
            match ToastNotificationManager::CreateToastNotifierWithId(&HSTRING::from(AUMID)) {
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
        assert!(x.starts_with(r#"<toast launch="fluenttime://open/home" activationType="protocol">"#));
        assert!(x.contains("<text>久坐提醒 &lt;测试&gt;</text>"));
        assert!(x.contains("<text>第一行 &amp; 更多</text><text>第二行 · 第三行</text>"));
        assert!(x.contains(r#"arguments="fluenttime://snooze/sedentary?minutes=10&amp;x=1""#));
        assert!(x.contains(r#"activationType="system" arguments="dismiss""#));
        assert!(x.ends_with("</actions></toast>"));
    }
}
