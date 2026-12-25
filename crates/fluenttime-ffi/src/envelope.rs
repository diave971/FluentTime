use serde::{Deserialize, Serialize};

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct FfiError {
    pub code: String,
    pub message: String,
    pub retryable: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct FfiEnvelope<T> {
    pub ok: bool,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub data: Option<T>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub error: Option<FfiError>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub source: Option<String>,
}

impl<T: Serialize> FfiEnvelope<T> {
    pub fn ok(data: T, source: impl Into<String>) -> Self {
        Self {
            ok: true,
            data: Some(data),
            error: None,
            source: Some(source.into()),
        }
    }

    pub fn err(
        code: impl Into<String>,
        message: impl Into<String>,
        retryable: bool,
    ) -> FfiEnvelope<T> {
        FfiEnvelope {
            ok: false,
            data: None,
            error: Some(FfiError {
                code: code.into(),
                message: message.into(),
                retryable,
            }),
            source: None,
        }
    }

    pub fn to_json_bytes(&self) -> Vec<u8> {
        serde_json::to_vec(self).unwrap_or_else(|e| {
            format!(
                r#"{{"ok":false,"error":{{"code":"SERIALIZE_ERROR","message":"{}","retryable":false}}}}"#,
                e.to_string().replace('"', "\\\"")
            )
            .into_bytes()
        })
    }
}
