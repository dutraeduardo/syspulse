//! Minimal HTTP/1.1 client over `std::net::TcpStream` with timeouts and backoff.

use std::fmt;
use std::io::{Read, Write};
use std::net::{TcpStream, ToSocketAddrs};
use std::time::Duration;

/// Connect timeout enforced on every ingestion request.
const CONNECT_TIMEOUT: Duration = Duration::from_secs(3);
/// Read/write timeout enforced on every ingestion request.
const IO_TIMEOUT: Duration = Duration::from_secs(4);
/// Upper bound for exponential retry backoff.
const MAX_BACKOFF: Duration = Duration::from_secs(30);

/// Parsed HTTP target endpoint.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct HttpTarget {
    /// Hostname or IP address (IPv4 or IPv6).
    pub host: String,
    /// TCP port number (default `80` when omitted).
    pub port: u16,
    /// Request path starting with `/`.
    pub path: String,
}

/// Error produced during endpoint parsing or HTTP delivery.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct TransportError(pub String);

impl fmt::Display for TransportError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(&self.0)
    }
}

impl std::error::Error for TransportError {}

impl HttpTarget {
    /// Parses an `http://host[:port]/path` URL into connection parts.
    pub fn parse(url: &str) -> Result<Self, TransportError> {
        if has_control_or_whitespace(url) {
            return Err(TransportError(
                "endpoint URL must not contain control characters or whitespace".to_string(),
            ));
        }

        let rest = url
            .strip_prefix("http://")
            .ok_or_else(|| TransportError("only http:// URLs are supported".to_string()))?;

        let (authority, path) = match rest.find('/') {
            Some(idx) => (&rest[..idx], &rest[idx..]),
            None => (rest, "/"),
        };

        let (host, port) = if authority.starts_with('[') {
            let end = authority
                .find(']')
                .ok_or_else(|| TransportError("unclosed IPv6 literal in URL".to_string()))?;
            let host = authority[1..end].to_string();
            let after = &authority[end + 1..];
            let port = if let Some(p) = after.strip_prefix(':') {
                p.parse::<u16>()
                    .map_err(|_| TransportError(format!("invalid port '{p}'")))?
            } else if after.is_empty() {
                80
            } else {
                return Err(TransportError(format!("invalid IPv6 authority '{authority}'")));
            };
            (host, port)
        } else if let Some((h, p)) = authority.rsplit_once(':') {
            let port = p
                .parse::<u16>()
                .map_err(|_| TransportError(format!("invalid port '{p}'")))?;
            (h.to_string(), port)
        } else {
            (authority.to_string(), 80)
        };

        if host.is_empty() {
            return Err(TransportError("empty host in endpoint URL".to_string()));
        }

        Ok(Self {
            host,
            port,
            path: path.to_string(),
        })
    }

    /// Formats `host:port` with brackets around IPv6 literals for sockets and HTTP `Host`.
    pub fn authority(&self) -> String {
        if self.host.contains(':') {
            format!("[{}]:{}", self.host, self.port)
        } else {
            format!("{}:{}", self.host, self.port)
        }
    }
}

fn has_control_or_whitespace(value: &str) -> bool {
    value.bytes().any(|b| b <= 0x20 || b == 0x7f)
}

/// Sends a JSON payload via HTTP/1.1 `POST` and validates a `2xx` status code.
pub fn post_json(
    target: &HttpTarget,
    body: &str,
    api_key: Option<&str>,
) -> Result<u16, TransportError> {
    if has_control_or_whitespace(&target.host) || has_control_or_whitespace(&target.path) {
        return Err(TransportError(
            "invalid characters in target host or path".to_string(),
        ));
    }
    if let Some(key) = api_key {
        if key.bytes().any(|b| b < 0x20 || b == 0x7f) {
            return Err(TransportError(
                "SYSPULSE_API_KEY must not contain control characters".to_string(),
            ));
        }
    }

    let authority = target.authority();
    let addr = authority
        .to_socket_addrs()
        .map_err(|e| TransportError(format!("dns resolution failed: {e}")))?
        .next()
        .ok_or_else(|| TransportError("no socket addresses resolved".to_string()))?;

    let mut stream = TcpStream::connect_timeout(&addr, CONNECT_TIMEOUT)
        .map_err(|e| TransportError(format!("connect failed: {e}")))?;
    let _ = stream.set_read_timeout(Some(IO_TIMEOUT));
    let _ = stream.set_write_timeout(Some(IO_TIMEOUT));

    let mut request = String::with_capacity(body.len() + 256);
    request.push_str(&format!(
        "POST {} HTTP/1.1\r\nHost: {}\r\nContent-Type: application/json\r\nContent-Length: {}\r\nConnection: close\r\nUser-Agent: syspulse-agent/{}\r\n",
        target.path,
        authority,
        body.len(),
        env!("CARGO_PKG_VERSION")
    ));
    if let Some(key) = api_key {
        request.push_str(&format!("X-Api-Key: {key}\r\n"));
    }
    request.push_str("\r\n");
    request.push_str(body);

    stream
        .write_all(request.as_bytes())
        .map_err(|e| TransportError(format!("write failed: {e}")))?;
    stream
        .flush()
        .map_err(|e| TransportError(format!("flush failed: {e}")))?;

    let mut buf = [0u8; 512];
    let mut read_len = 0;
    while read_len < buf.len() {
        let n = stream
            .read(&mut buf[read_len..])
            .map_err(|e| TransportError(format!("read failed: {e}")))?;
        if n == 0 {
            break;
        }
        read_len += n;
        if buf[..read_len].contains(&b'\n') {
            break;
        }
    }
    if read_len == 0 {
        return Err(TransportError("empty HTTP response".to_string()));
    }

    let head = String::from_utf8_lossy(&buf[..read_len]);
    let status = parse_status_code(&head)?;
    if (200..300).contains(&status) {
        Ok(status)
    } else {
        Err(TransportError(format!("server returned HTTP {status}")))
    }
}

/// Parses the numeric HTTP status code from the response status line.
pub fn parse_status_code(response_head: &str) -> Result<u16, TransportError> {
    let status_line = response_head
        .lines()
        .next()
        .ok_or_else(|| TransportError("missing HTTP status line".to_string()))?;
    let mut parts = status_line.split_whitespace();
    let _proto = parts.next();
    let code = parts
        .next()
        .ok_or_else(|| TransportError(format!("malformed status line '{status_line}'")))?;
    code.parse::<u16>()
        .map_err(|_| TransportError(format!("invalid status code '{code}'")))
}

/// Computes exponential backoff duration clamped to 30 seconds.
pub fn next_backoff(current: Duration) -> Duration {
    let doubled = current.saturating_mul(2);
    if doubled > MAX_BACKOFF {
        MAX_BACKOFF
    } else {
        doubled.max(Duration::from_secs(1))
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn parses_http_targets_and_status_lines() {
        let target = HttpTarget::parse("http://127.0.0.1:5190/api/v1/ingest").expect("parse");
        assert_eq!(target.host, "127.0.0.1");
        assert_eq!(target.port, 5190);
        assert_eq!(target.path, "/api/v1/ingest");

        let v6 = HttpTarget::parse("http://[::1]:8080/ingest").expect("parse v6");
        assert_eq!(v6.host, "::1");
        assert_eq!(v6.port, 8080);
        assert_eq!(v6.authority(), "[::1]:8080");

        assert!(HttpTarget::parse("http://127.0.0.1:5190/ingest\r\nX-Inject: 1").is_err());
        assert!(HttpTarget::parse("http://[::1]garbage/ingest").is_err());
        assert!(post_json(&target, "{}", Some("bad\r\nkey")).is_err());

        assert_eq!(parse_status_code("HTTP/1.1 202 Accepted\r\n").expect("202"), 202);
        assert_eq!(next_backoff(Duration::from_secs(20)), Duration::from_secs(30));
    }
}
