use std::ffi::{CStr, c_char};
use std::panic::catch_unwind;
use std::path::PathBuf;

use crate::commands;
use crate::envelope::FfiEnvelope;

#[repr(C)]
pub struct FfiBuffer {
    pub ptr: *mut u8,
    pub len: usize,
    pub capacity: usize,
}

impl FfiBuffer {
    pub fn from_vec(mut v: Vec<u8>) -> Self {
        let ptr = v.as_mut_ptr();
        let len = v.len();
        let capacity = v.capacity();
        std::mem::forget(v);
        Self { ptr, len, capacity }
    }

    pub fn empty() -> Self {
        Self {
            ptr: std::ptr::null_mut(),
            len: 0,
            capacity: 0,
        }
    }
}

#[unsafe(no_mangle)]
#[allow(clippy::not_unsafe_ptr_arg_deref)]
pub extern "C" fn fluenttime_init_core(
    data_dir: *const c_char,
    out_buf: *mut FfiBuffer,
) -> i32 {
    let result = catch_unwind(|| {
        let custom_dir = if !data_dir.is_null() {
            // SAFETY: 调用方传入以 NUL 结尾的 UTF-8 C 字符串
            let s = unsafe { CStr::from_ptr(data_dir).to_str().unwrap_or("") }.trim();
            if s.is_empty() {
                None
            } else {
                Some(PathBuf::from(s))
            }
        } else {
            None
        };

        let init_res = commands::init_core(custom_dir);

        if !out_buf.is_null() {
            match init_res {
                Ok(info) => {
                    let bytes = FfiEnvelope::ok(info, "core:init").to_json_bytes();
                    // SAFETY: out_buf 非空且由调用方提供有效可写内存
                    unsafe {
                        *out_buf = FfiBuffer::from_vec(bytes);
                    }
                    0
                }
                Err(msg) => {
                    let bytes = FfiEnvelope::<()>::err("INIT_FAILED", msg, false).to_json_bytes();
                    // SAFETY: 同上
                    unsafe {
                        *out_buf = FfiBuffer::from_vec(bytes);
                    }
                    -1
                }
            }
        } else if init_res.is_ok() {
            0
        } else {
            -1
        }
    });

    result.unwrap_or(-999)
}

#[unsafe(no_mangle)]
pub extern "C" fn fluenttime_free_buffer(buf: FfiBuffer) {
    let _ = catch_unwind(|| {
        if !buf.ptr.is_null() && buf.capacity > 0 {
            // SAFETY: buf 必须来自本库 FfiBuffer::from_vec 且只释放一次
            unsafe {
                drop(Vec::from_raw_parts(buf.ptr, buf.len, buf.capacity));
            }
        }
    });
}

#[unsafe(no_mangle)]
#[allow(clippy::not_unsafe_ptr_arg_deref)]
pub extern "C" fn fluenttime_invoke(
    cmd: *const c_char,
    payload_ptr: *const u8,
    payload_len: usize,
    out_buf: *mut FfiBuffer,
) -> i32 {
    let result = catch_unwind(|| {
        if out_buf.is_null() || cmd.is_null() {
            return -2;
        }

        // SAFETY: cmd 由调用方传入 NUL 结尾 UTF-8 字符串
        let cmd_str = unsafe { CStr::from_ptr(cmd).to_str().unwrap_or("") };
        let payload_slice = if !payload_ptr.is_null() && payload_len > 0 {
            // SAFETY: 调用方保证 payload_ptr 指向至少 payload_len 字节可读内存
            unsafe { std::slice::from_raw_parts(payload_ptr, payload_len) }
        } else {
            &[]
        };

        let resp_bytes = commands::dispatch(cmd_str, payload_slice);

        // SAFETY: out_buf 非空且由调用方提供有效可写内存
        unsafe {
            *out_buf = FfiBuffer::from_vec(resp_bytes);
        }
        0
    });

    result.unwrap_or(-999)
}
