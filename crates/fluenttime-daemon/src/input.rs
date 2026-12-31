//! Raw Input（`RIDEV_INPUTSINK`）：按键、点击、滚轮、鼠标移动距离。
//!
//! WM_INPUT 的处理必须很轻：栈上缓冲、不分配内存。隐私红线：只计数，不保存按键顺序或内容。

use fluenttime_core::daytime::TimeZone;
use windows_sys::Win32::Foundation::{HWND, LPARAM, POINT, RECT};
use windows_sys::Win32::Graphics::Gdi::{
    GetMonitorInfoW, MONITOR_DEFAULTTONEAREST, MONITORINFO, MonitorFromPoint,
};
use windows_sys::Win32::UI::HiDpi::{GetDpiForMonitor, MDT_EFFECTIVE_DPI};
use windows_sys::Win32::UI::Input::KeyboardAndMouse::GetAsyncKeyState;
use windows_sys::Win32::UI::Input::{
    GetRawInputData, HRAWINPUT, MOUSE_MOVE_ABSOLUTE, RAWINPUT, RAWINPUTDEVICE, RAWINPUTHEADER,
    RAWKEYBOARD, RAWMOUSE, RID_INPUT, RIDEV_INPUTSINK, RIM_TYPEKEYBOARD, RIM_TYPEMOUSE,
    RegisterRawInputDevices,
};
use windows_sys::Win32::UI::WindowsAndMessaging::{
    CURSORINFO, GetCursorInfo, RI_KEY_BREAK, RI_MOUSE_HWHEEL, RI_MOUSE_WHEEL, WHEEL_DELTA,
};

use crate::counts::Button;
use crate::keys::{self, KeyState};
use crate::recorder::Recorder;

const RI_MOUSE_LEFT_DOWN: u16 = 0x0001;
const RI_MOUSE_RIGHT_DOWN: u16 = 0x0004;
const RI_MOUSE_MIDDLE_DOWN: u16 = 0x0010;
const RI_MOUSE_BUTTON_4_DOWN: u16 = 0x0040;
const RI_MOUSE_BUTTON_5_DOWN: u16 = 0x0100;
const RI_MOUSE_ANY_BUTTON_DOWN: u16 = RI_MOUSE_LEFT_DOWN
    | RI_MOUSE_RIGHT_DOWN
    | RI_MOUSE_MIDDLE_DOWN
    | RI_MOUSE_BUTTON_4_DOWN
    | RI_MOUSE_BUTTON_5_DOWN;
/// 单次事件里光标跳得比这还远，认为是程序瞬移光标，不计距离
const MAX_JUMP_PX: f64 = 1500.0;
const MM_PER_INCH: f64 = 25.4;

pub fn register(hwnd: HWND) -> bool {
    let dev = |usage| RAWINPUTDEVICE {
        usUsagePage: 0x01,
        usUsage: usage,
        dwFlags: RIDEV_INPUTSINK,
        hwndTarget: hwnd,
    };
    let rid = [dev(0x06), dev(0x02)]; // 键盘、鼠标
    unsafe {
        RegisterRawInputDevices(
            rid.as_ptr(),
            rid.len() as u32,
            size_of::<RAWINPUTDEVICE>() as u32,
        ) != 0
    }
}

#[derive(Default)]
pub struct InputTracker {
    keys: KeyState,
    wheel_acc: i32,
    last_pt: Option<POINT>,
    monitor: Option<(RECT, f64)>,
}

impl InputTracker {
    #[optimize(speed)]
    pub fn on_wm_input(
        &mut self,
        lparam: LPARAM,
        rec: &mut Recorder,
        tz: &dyn TimeZone,
        idle_secs: i64,
    ) -> bool {
        let mut raw: RAWINPUT = unsafe { std::mem::zeroed() };
        let mut size = size_of::<RAWINPUT>() as u32;
        let n = unsafe {
            GetRawInputData(
                lparam as HRAWINPUT,
                RID_INPUT,
                (&mut raw as *mut RAWINPUT).cast(),
                &mut size,
                size_of::<RAWINPUTHEADER>() as u32,
            )
        };
        if n == 0 || n == u32::MAX {
            return false;
        }
        if !rec.is_recording() {
            return false;
        }
        let now = crate::win::now_unix();
        match raw.header.dwType {
            RIM_TYPEKEYBOARD => self.on_key(unsafe { raw.data.keyboard }, rec, now, tz, idle_secs),
            RIM_TYPEMOUSE => self.on_mouse(unsafe { raw.data.mouse }, rec, now, idle_secs),
            _ => false,
        }
    }

    #[optimize(speed)]
    fn on_key(
        &mut self,
        kb: RAWKEYBOARD,
        rec: &mut Recorder,
        now: i64,
        tz: &dyn TimeZone,
        idle_secs: i64,
    ) -> bool {
        if !rec.is_recording() {
            return false;
        }
        let Some(vk) = keys::normalize_vk(kb.VKey, kb.MakeCode, kb.Flags) else {
            return false;
        };
        if kb.Flags as u32 & RI_KEY_BREAK != 0 {
            self.keys.release(vk);
            return false;
        }
        // 确认发生真实按键按下（含长按重复）后再唤醒并记录活跃。
        rec.note_input(now, idle_secs);
        if !self.keys.press(vk) {
            return true; // 长按重复：确认活跃但不重复计按键数
        }
        let combo = if keys::is_modifier(vk) {
            None
        } else {
            keys::match_shortcut(self.keys.modifiers(), vk)
        };
        rec.add_key(vk, combo, now, tz);
        true
    }

    #[optimize(speed)]
    fn on_mouse(&mut self, m: RAWMOUSE, rec: &mut Recorder, now: i64, idle_secs: i64) -> bool {
        self.on_mouse_with(m, rec, now, idle_secs, query_cursor, Self::dpi_at)
    }

    #[optimize(speed)]
    fn on_mouse_with(
        &mut self,
        m: RAWMOUSE,
        rec: &mut Recorder,
        now: i64,
        idle_secs: i64,
        get_cursor: impl FnOnce() -> Option<CURSORINFO>,
        dpi_at: impl FnOnce(&mut Self, POINT) -> f64,
    ) -> bool {
        if !rec.is_recording() {
            return false;
        }
        let (flags, data) = unsafe {
            let b = m.Anonymous.Anonymous;
            (b.usButtonFlags, b.usButtonData)
        };
        let button_down = flags & RI_MOUSE_ANY_BUTTON_DOWN != 0;
        let wheel_active = flags as u32 & (RI_MOUSE_WHEEL | RI_MOUSE_HWHEEL) != 0 && data != 0;
        let is_abs = m.usFlags & MOUSE_MOVE_ABSOLUTE != 0;
        let rel_moved = !is_abs && (m.lLastX != 0 || m.lLastY != 0);

        let mut cursor_sample: Option<(POINT, CURSORINFO)> = None;
        let mut moved = rel_moved;
        if rel_moved || is_abs {
            if let Some(cursor) = get_cursor() {
                let p = cursor.ptScreenPos;
                if let Some(last) = self.last_pt.replace(p) {
                    if last.x != p.x || last.y != p.y {
                        moved = true;
                    }
                    cursor_sample = Some((last, cursor));
                }
            } else {
                self.last_pt = None;
            }
        }

        if !(button_down || wheel_active || moved) {
            return false;
        }

        rec.note_input(now, idle_secs);

        if flags & RI_MOUSE_LEFT_DOWN != 0 {
            rec.add_click(Button::Left, now);
        }
        if flags & RI_MOUSE_RIGHT_DOWN != 0 {
            rec.add_click(Button::Right, now);
        }
        if flags & RI_MOUSE_MIDDLE_DOWN != 0 {
            rec.add_click(Button::Middle, now);
        }
        if wheel_active {
            self.wheel_acc += (data as i16 as i32).abs();
            let ticks = self.wheel_acc / WHEEL_DELTA as i32;
            if ticks > 0 {
                self.wheel_acc %= WHEEL_DELTA as i32;
                rec.add_scroll(ticks as i64, now);
            }
        }
        if let Some((last, cursor)) = cursor_sample
            && rec.current_app().is_some()
        {
            let p = cursor.ptScreenPos;
            let mm = move_mm(last, &cursor, &m, || dpi_at(self, p));
            if mm > 0.0 {
                rec.add_mouse_mm(mm, now);
            }
        }
        true
    }

    /// 光标所在显示器的有效 DPI（缓存显示器矩形，离开矩形才重新查）。
    fn dpi_at(&mut self, p: POINT) -> f64 {
        if let Some((r, dpi)) = self.monitor
            && p.x >= r.left
            && p.x < r.right
            && p.y >= r.top
            && p.y < r.bottom
        {
            return dpi;
        }
        unsafe {
            let mon = MonitorFromPoint(p, MONITOR_DEFAULTTONEAREST);
            let mut mi: MONITORINFO = std::mem::zeroed();
            mi.cbSize = size_of::<MONITORINFO>() as u32;
            let (mut x, mut y) = (96u32, 96u32);
            let dpi = if GetDpiForMonitor(mon, MDT_EFFECTIVE_DPI, &mut x, &mut y) == 0 && x > 0 {
                x as f64
            } else {
                96.0
            };
            if GetMonitorInfoW(mon, &mut mi) != 0 {
                self.monitor = Some((mi.rcMonitor, dpi));
            }
            dpi
        }
    }

    /// 显示器布局或 DPI 变了。
    pub fn invalidate_monitors(&mut self) {
        self.monitor = None;
        self.last_pt = None;
    }

    /// 锁屏 / 睡眠 / 暂停时清空按下状态和光标位置。
    pub fn reset(&mut self) {
        self.keys.clear();
        self.wheel_acc = 0;
        self.invalidate_monitors();
    }

    /// 定时校正：丢了抬起事件（例如管理员窗口在前台时松开）的键，按系统真实状态清掉。
    pub fn reconcile_keys(&mut self) {
        if !self.keys.any_down() {
            return;
        }
        for vk in 1..=254u8 {
            if self.keys.is_down(vk) && unsafe { GetAsyncKeyState(vk as i32) } as u16 & 0x8000 == 0
            {
                self.keys.release(vk);
            }
        }
    }
}

#[optimize(speed)]
fn query_cursor() -> Option<CURSORINFO> {
    let mut cursor = CURSORINFO {
        cbSize: size_of::<CURSORINFO>() as u32,
        ..Default::default()
    };
    (unsafe { GetCursorInfo(&mut cursor) } != 0).then_some(cursor)
}

/// 按屏幕像素计算里程。只有光标隐藏且被固定时才估算原始移动距离。
/// Raw Input 不提供鼠标的实际 CPI，锁定时按 800 CPI 估算，避免受显示缩放影响。
#[optimize(speed)]
fn move_mm(last: POINT, cursor: &CURSORINFO, m: &RAWMOUSE, dpi: impl FnOnce() -> f64) -> f64 {
    let p = cursor.ptScreenPos;
    let px = (f64::from(p.x) - f64::from(last.x)).hypot(f64::from(p.y) - f64::from(last.y));
    if px > 0.0 {
        return if px < MAX_JUMP_PX {
            px / dpi() * MM_PER_INCH
        } else {
            0.0
        };
    }
    if cursor.flags != 0 || m.usFlags & MOUSE_MOVE_ABSOLUTE != 0 {
        return 0.0;
    }
    const ESTIMATED_CPI: f64 = 800.0;
    let counts = f64::from(m.lLastX).hypot(f64::from(m.lLastY));
    counts / ESTIMATED_CPI * MM_PER_INCH
}

#[cfg(test)]
mod tests {
    use super::*;
    use fluenttime_core::daytime::{DayStart, FixedOffset};
    use windows_sys::Win32::UI::WindowsAndMessaging::CURSOR_SHOWING;

    const TZ: FixedOffset = FixedOffset(8 * 3600);
    const IDLE_SECS: i64 = 300;
    const RI_MOUSE_LEFT_UP: u16 = 0x0002;

    fn raw_key(vkey: u16, make: u16, flags: u16) -> RAWKEYBOARD {
        RAWKEYBOARD {
            MakeCode: make,
            Flags: flags,
            VKey: vkey,
            ..Default::default()
        }
    }

    fn raw_mouse(us_flags: u16, button_flags: u16, button_data: u16, dx: i32, dy: i32) -> RAWMOUSE {
        let mut m = RAWMOUSE {
            usFlags: us_flags,
            lLastX: dx,
            lLastY: dy,
            ..Default::default()
        };
        m.Anonymous.Anonymous.usButtonFlags = button_flags;
        m.Anonymous.Anonymous.usButtonData = button_data;
        m
    }

    fn showing_cursor(x: i32, y: i32) -> CURSORINFO {
        CURSORINFO {
            cbSize: size_of::<CURSORINFO>() as u32,
            flags: CURSOR_SHOWING,
            ptScreenPos: POINT { x, y },
            ..Default::default()
        }
    }

    fn away_recorder_with_cursor(tracker: &mut InputTracker) -> Recorder {
        let mut rec = Recorder::new(DayStart::default());
        rec.set_foreground(Some(1), 0);
        // 离开前先建立一次 last_pt 基线
        assert!(tracker.on_mouse_with(
            raw_mouse(0, 0, 0, 1, 0),
            &mut rec,
            100,
            IDLE_SECS,
            || Some(showing_cursor(500, 500)),
            |_, _| 96.0,
        ));
        assert!(rec.go_away(100, 400));
        assert!(rec.is_away());
        assert_eq!(rec.current_app(), None);
        rec
    }

    #[test]
    fn raw_motion_requires_a_hidden_stationary_cursor_and_relative_input() {
        let center = POINT { x: 960, y: 540 };
        let mut cursor = CURSORINFO {
            ptScreenPos: center,
            ..Default::default()
        };
        let mut mouse = RAWMOUSE {
            lLastX: 3,
            lLastY: 4,
            ..Default::default()
        };
        assert_eq!(
            move_mm(center, &cursor, &mouse, || 192.0),
            5.0 / 800.0 * MM_PER_INCH
        );
        mouse.usFlags = MOUSE_MOVE_ABSOLUTE;
        assert_eq!(move_mm(center, &cursor, &mouse, || 96.0), 0.0);
        mouse.usFlags = 0;
        cursor.flags = CURSOR_SHOWING;
        let edge = POINT { x: 0, y: 100 };
        cursor.ptScreenPos = edge;
        assert_eq!(move_mm(edge, &cursor, &mouse, || 96.0), 0.0);
        assert_eq!(
            move_mm(POINT { x: 6, y: 108 }, &cursor, &mouse, || 96.0),
            10.0 / 96.0 * MM_PER_INCH
        );
        assert_eq!(
            move_mm(POINT { x: 2000, y: 100 }, &cursor, &mouse, || 96.0),
            0.0
        );
    }

    #[test]
    fn zero_motion_mouse_and_key_up_do_not_wake_away() {
        let mut tracker = InputTracker::default();
        let mut rec = away_recorder_with_cursor(&mut tracker);

        // 无线鼠标 5 分钟休眠空包（零位移、无按键、无滚轮）
        assert!(!tracker.on_mouse_with(
            raw_mouse(0, 0, 0, 0, 0),
            &mut rec,
            403,
            IDLE_SECS,
            || Some(showing_cursor(500, 500)),
            |_, _| 96.0,
        ));
        // 绝对坐标模式但光标原地未动
        assert!(!tracker.on_mouse_with(
            raw_mouse(MOUSE_MOVE_ABSOLUTE, 0, 0, 32768, 32768),
            &mut rec,
            404,
            IDLE_SECS,
            || Some(showing_cursor(500, 500)),
            |_, _| 96.0,
        ));
        assert!(!tracker.on_mouse_with(
            raw_mouse(MOUSE_MOVE_ABSOLUTE, 0, 0, 0, 0),
            &mut rec,
            405,
            IDLE_SECS,
            || Some(showing_cursor(500, 500)),
            |_, _| 96.0,
        ));
        // 仅鼠标按键抬起或滚轮增量为 0
        assert!(!tracker.on_mouse_with(
            raw_mouse(0, RI_MOUSE_LEFT_UP, 0, 0, 0),
            &mut rec,
            406,
            IDLE_SECS,
            || Some(showing_cursor(500, 500)),
            |_, _| 96.0,
        ));
        assert!(!tracker.on_mouse_with(
            raw_mouse(0, RI_MOUSE_WHEEL as u16, 0, 0, 0),
            &mut rec,
            407,
            IDLE_SECS,
            || Some(showing_cursor(500, 500)),
            |_, _| 96.0,
        ));
        // 键抬起与无效键码
        assert!(!tracker.on_key(
            raw_key(u16::from(b'A'), 0x1E, RI_KEY_BREAK as u16),
            &mut rec,
            408,
            &TZ,
            IDLE_SECS,
        ));
        assert!(!tracker.on_key(raw_key(0, 0, 0), &mut rec, 409, &TZ, IDLE_SECS));
        assert!(!tracker.on_key(raw_key(0xFF, 0, 0), &mut rec, 410, &TZ, IDLE_SECS));

        assert!(rec.is_away());
        assert_eq!(rec.away_since(), Some(100));
        // AWAY 期间不得丢弃 last_pt，确保后续绝对坐标真实移动能立即识别
        assert_eq!(tracker.last_pt.map(|p| (p.x, p.y)), Some((500, 500)));
        assert!(rec.live_delta(410).input.is_empty());
    }

    #[test]
    fn real_key_press_and_hold_wake_and_count() {
        let mut tracker = InputTracker::default();
        let mut rec = away_recorder_with_cursor(&mut tracker);

        // 真实按键按下：立即唤醒并计 1 次按键
        assert!(tracker.on_key(
            raw_key(u16::from(b'A'), 0x1E, 0),
            &mut rec,
            450,
            &TZ,
            IDLE_SECS
        ));
        assert!(!rec.is_away());
        assert_eq!(rec.current_app(), Some(1));
        assert_eq!(rec.live_delta(451).input[0].counts.keys, 1);

        // 长按重复：仍视为有效活跃输入，但不重复累加按键次数
        assert!(tracker.on_key(
            raw_key(u16::from(b'A'), 0x1E, 0),
            &mut rec,
            451,
            &TZ,
            IDLE_SECS
        ));
        assert_eq!(rec.live_delta(452).input[0].counts.keys, 1);

        // 抬起不触发 note_input，但正常释放键状态
        assert!(!tracker.on_key(
            raw_key(u16::from(b'A'), 0x1E, RI_KEY_BREAK as u16),
            &mut rec,
            452,
            &TZ,
            IDLE_SECS,
        ));
        assert!(tracker.on_key(
            raw_key(u16::from(b'A'), 0x1E, 0),
            &mut rec,
            453,
            &TZ,
            IDLE_SECS
        ));
        assert_eq!(rec.live_delta(454).input[0].counts.keys, 2);
    }

    #[test]
    fn real_mouse_click_xbutton_scroll_and_move_wake_and_count() {
        // 1. 左键点击唤醒并计数
        let mut tracker = InputTracker::default();
        let mut rec = away_recorder_with_cursor(&mut tracker);
        assert!(tracker.on_mouse_with(
            raw_mouse(0, RI_MOUSE_LEFT_DOWN, 0, 0, 0),
            &mut rec,
            450,
            IDLE_SECS,
            || Some(showing_cursor(500, 500)),
            |_, _| 96.0,
        ));
        assert!(!rec.is_away());
        assert_eq!(rec.live_delta(451).input[0].counts.lclick, 1);

        // 2. XBUTTON1 / XBUTTON2 按下也能唤醒
        let mut tracker = InputTracker::default();
        let mut rec = away_recorder_with_cursor(&mut tracker);
        assert!(tracker.on_mouse_with(
            raw_mouse(0, RI_MOUSE_BUTTON_4_DOWN, 0, 0, 0),
            &mut rec,
            450,
            IDLE_SECS,
            || Some(showing_cursor(500, 500)),
            |_, _| 96.0,
        ));
        assert!(!rec.is_away());

        let mut tracker = InputTracker::default();
        let mut rec = away_recorder_with_cursor(&mut tracker);
        assert!(tracker.on_mouse_with(
            raw_mouse(0, RI_MOUSE_BUTTON_5_DOWN, 0, 0, 0),
            &mut rec,
            450,
            IDLE_SECS,
            || Some(showing_cursor(500, 500)),
            |_, _| 96.0,
        ));
        assert!(!rec.is_away());

        // 3. 非零滚轮（含负向水平滚轮）唤醒并计滚轮格数
        let mut tracker = InputTracker::default();
        let mut rec = away_recorder_with_cursor(&mut tracker);
        assert!(tracker.on_mouse_with(
            raw_mouse(0, RI_MOUSE_HWHEEL as u16, (-120i16) as u16, 0, 0),
            &mut rec,
            450,
            IDLE_SECS,
            || Some(showing_cursor(500, 500)),
            |_, _| 96.0,
        ));
        assert!(!rec.is_away());
        assert_eq!(rec.live_delta(451).input[0].counts.scroll, 1);

        // 4. 相对位移唤醒并累计鼠标移动距离
        let mut tracker = InputTracker::default();
        let mut rec = away_recorder_with_cursor(&mut tracker);
        assert!(tracker.on_mouse_with(
            raw_mouse(0, 0, 0, 12, 0),
            &mut rec,
            450,
            IDLE_SECS,
            || Some(showing_cursor(512, 500)),
            |_, _| 96.0,
        ));
        assert!(!rec.is_away());
        assert!(rec.live_delta(451).input[0].counts.mouse_mm >= 3);

        // 5. 绝对坐标真实移动（即使 lLastX==0 && lLastY==0，靠保留的 last_pt 判断光标真动）立即唤醒并计数
        let mut tracker = InputTracker::default();
        let mut rec = away_recorder_with_cursor(&mut tracker);
        // 先来一次空包确认不会抹掉 last_pt
        assert!(!tracker.on_mouse_with(
            raw_mouse(MOUSE_MOVE_ABSOLUTE, 0, 0, 0, 0),
            &mut rec,
            403,
            IDLE_SECS,
            || Some(showing_cursor(500, 500)),
            |_, _| 96.0,
        ));
        assert!(rec.is_away());
        assert!(tracker.on_mouse_with(
            raw_mouse(MOUSE_MOVE_ABSOLUTE, 0, 0, 0, 0),
            &mut rec,
            450,
            IDLE_SECS,
            || Some(showing_cursor(520, 500)),
            |_, _| 96.0,
        ));
        assert!(!rec.is_away());
        assert!(rec.live_delta(451).input[0].counts.mouse_mm >= 5);
    }
}
