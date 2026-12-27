//! 通知历史（`notification_log` 表）：daemon 每发出一条提醒 / 每日汇总 / 成就通知就记一条，
//! 通知管理页用 [`recent_notifications`] 展示近期通知记录。
//!
//! 仅记录通知标题与正文，不涉及任何按键内容或窗口标题。

use rusqlite::{Connection, params};

use crate::db::Result;

/// 久坐提醒
pub const KIND_SEDENTARY: &str = "sedentary";
/// 护眼 20-20-20
pub const KIND_EYE: &str = "eye";
/// 深夜
pub const KIND_LATE_NIGHT: &str = "late_night";
/// 应用额度
pub const KIND_APP_LIMIT: &str = "app_limit";
/// 早安仪式
pub const KIND_MORNING: &str = "morning";
/// 收工总结
pub const KIND_WRAP_UP: &str = "wrapup";
/// 里程碑
pub const KIND_MILESTONE: &str = "milestone";
/// 安装后的欢迎
pub const KIND_WELCOME: &str = "welcome";
/// 成就解锁
pub const KIND_ACHIEVEMENT: &str = "achievement";
/// 测试通知
pub const KIND_TEST: &str = "test";

/// 表里最多保留多少条（写入时顺手清理更早的）。
pub const KEEP_ROWS: i64 = 500;

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct NotificationEntry {
    pub ts: i64,
    /// 上面的 `KIND_*` 之一
    pub kind: String,
    pub title: String,
    pub body: String,
}

/// 记一条通知，并只保留最近 [`KEEP_ROWS`] 条。
pub fn log_notification(
    conn: &Connection,
    ts: i64,
    kind: &str,
    title: &str,
    body: &str,
) -> Result<()> {
    conn.execute(
        "INSERT INTO notification_log(ts, kind, title, body) VALUES (?1, ?2, ?3, ?4)",
        params![ts, kind, title, body],
    )?;
    conn.execute(
        "DELETE FROM notification_log WHERE rowid NOT IN
           (SELECT rowid FROM notification_log ORDER BY ts DESC, rowid DESC LIMIT ?1)",
        [KEEP_ROWS],
    )?;
    Ok(())
}

/// 最近的 `limit` 条通知，新的在前。
pub fn recent_notifications(conn: &Connection, limit: usize) -> Result<Vec<NotificationEntry>> {
    let mut stmt = conn.prepare_cached(
        "SELECT ts, kind, title, body FROM notification_log
         ORDER BY ts DESC, rowid DESC LIMIT ?1",
    )?;
    let rows = stmt.query_map([limit.min(i64::MAX as usize) as i64], |r| {
        Ok(NotificationEntry {
            ts: r.get(0)?,
            kind: r.get(1)?,
            title: r.get(2)?,
            body: r.get(3)?,
        })
    })?;
    Ok(rows.collect::<rusqlite::Result<_>>()?)
}

/// 通知历史总条数。
pub fn count_notifications(conn: &Connection) -> Result<usize> {
    let n: i64 = conn.query_row("SELECT COUNT(*) FROM notification_log", [], |r| r.get(0))?;
    Ok(n.max(0) as usize)
}

/// 指定时间范围 `[start_ts, end_ts)` 内的通知条数。
pub fn count_notifications_in(conn: &Connection, start_ts: i64, end_ts: i64) -> Result<usize> {
    let n: i64 = conn.query_row(
        "SELECT COUNT(*) FROM notification_log WHERE ts >= ?1 AND ts < ?2",
        params![start_ts, end_ts],
        |r| r.get(0),
    )?;
    Ok(n.max(0) as usize)
}

/// 清空通知历史表，返回删除条数。
pub fn clear_notifications(conn: &Connection) -> Result<usize> {
    Ok(conn.execute("DELETE FROM notification_log", [])?)
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::Db;

    #[test]
    fn log_and_query_newest_first() {
        let db = Db::open_in_memory().unwrap();
        let c = db.conn();
        assert!(recent_notifications(c, 10).unwrap().is_empty());
        log_notification(c, 100, KIND_SEDENTARY, "休息提醒", "已连续活跃 50 分钟").unwrap();
        log_notification(c, 200, KIND_MORNING, "早上好", "已累计记录第 3 天").unwrap();
        log_notification(
            c,
            200,
            KIND_ACHIEVEMENT,
            "初次记录",
            "首次启动 FluentTime 并开始统计",
        )
        .unwrap();
        let v = recent_notifications(c, 10).unwrap();
        assert_eq!(v.len(), 3);
        // 同一秒按写入顺序倒序
        assert_eq!(v[0].kind, KIND_ACHIEVEMENT);
        assert_eq!(v[1].kind, KIND_MORNING);
        assert_eq!(v[2].title, "休息提醒");
        assert_eq!(recent_notifications(c, 1).unwrap().len(), 1);
    }

    #[test]
    fn keeps_only_recent_rows() {
        let db = Db::open_in_memory().unwrap();
        let c = db.conn();
        for i in 0..(KEEP_ROWS + 20) {
            log_notification(c, i, KIND_EYE, "看看远处", "").unwrap();
        }
        let n: i64 = c
            .query_row("SELECT COUNT(*) FROM notification_log", [], |r| r.get(0))
            .unwrap();
        assert_eq!(n, KEEP_ROWS);
        let v = recent_notifications(c, 1000).unwrap();
        assert_eq!(v.first().unwrap().ts, KEEP_ROWS + 19);
        assert_eq!(v.last().unwrap().ts, 20);
    }

    #[test]
    fn delete_all_data_clears_log() {
        let db = Db::open_in_memory().unwrap();
        log_notification(db.conn(), 1, KIND_WELCOME, "你好", "").unwrap();
        crate::export::delete_all_data(&db).unwrap();
        assert!(recent_notifications(db.conn(), 10).unwrap().is_empty());
    }

    #[test]
    fn count_and_clear_notifications() {
        let db = Db::open_in_memory().unwrap();
        let c = db.conn();
        assert_eq!(count_notifications(c).unwrap(), 0);
        log_notification(c, 100, KIND_SEDENTARY, "休息提醒", "已连续活跃 50 分钟").unwrap();
        log_notification(c, 250, KIND_TEST, "测试通知", "通知通道正常").unwrap();
        assert_eq!(count_notifications(c).unwrap(), 2);
        assert_eq!(count_notifications_in(c, 200, 300).unwrap(), 1);
        assert_eq!(clear_notifications(c).unwrap(), 2);
        assert_eq!(count_notifications(c).unwrap(), 0);
    }
}
