use std::collections::BTreeMap;
use std::ffi::{CStr, CString};
use std::fs;
use std::os::raw::c_char;
use std::path::{Path, PathBuf};
use std::time::{SystemTime, UNIX_EPOCH};

const VC_DIR: &str = ".virgo_vc";
const OBJECTS_DIR: &str = "objects";
const COMMITS_DIR: &str = "commits";
const HEAD_FILE: &str = "HEAD";

fn sha256_bytes(data: &[u8]) -> String {
    const K: [u32; 64] = [
        0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
        0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
        0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
        0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
        0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
        0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
        0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
        0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2,
    ];

    let mut h: [u32; 8] = [
        0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a,
        0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19,
    ];

    let bit_len = (data.len() as u64).wrapping_mul(8);
    let mut padded = data.to_vec();
    padded.push(0x80);
    while (padded.len() % 64) != 56 {
        padded.push(0);
    }
    padded.extend_from_slice(&bit_len.to_be_bytes());

    for chunk in padded.chunks_exact(64) {
        let mut w = [0u32; 64];
        for i in 0..16 {
            let j = i * 4;
            w[i] = u32::from_be_bytes([chunk[j], chunk[j + 1], chunk[j + 2], chunk[j + 3]]);
        }
        for i in 16..64 {
            let s0 = w[i - 15].rotate_right(7) ^ w[i - 15].rotate_right(18) ^ (w[i - 15] >> 3);
            let s1 = w[i - 2].rotate_right(17) ^ w[i - 2].rotate_right(19) ^ (w[i - 2] >> 10);
            w[i] = w[i - 16].wrapping_add(s0).wrapping_add(w[i - 7]).wrapping_add(s1);
        }

        let [mut a, mut b, mut c, mut d, mut e, mut f, mut g, mut hh] = h;
        for i in 0..64 {
            let s1 = e.rotate_right(6) ^ e.rotate_right(11) ^ e.rotate_right(25);
            let ch = (e & f) ^ ((!e) & g);
            let temp1 = hh.wrapping_add(s1).wrapping_add(ch).wrapping_add(K[i]).wrapping_add(w[i]);
            let s0 = a.rotate_right(2) ^ a.rotate_right(13) ^ a.rotate_right(22);
            let maj = (a & b) ^ (a & c) ^ (b & c);
            let temp2 = s0.wrapping_add(maj);

            hh = g;
            g = f;
            f = e;
            e = d.wrapping_add(temp1);
            d = c;
            c = b;
            b = a;
            a = temp1.wrapping_add(temp2);
        }

        h[0] = h[0].wrapping_add(a);
        h[1] = h[1].wrapping_add(b);
        h[2] = h[2].wrapping_add(c);
        h[3] = h[3].wrapping_add(d);
        h[4] = h[4].wrapping_add(e);
        h[5] = h[5].wrapping_add(f);
        h[6] = h[6].wrapping_add(g);
        h[7] = h[7].wrapping_add(hh);
    }

    let mut out = String::with_capacity(64);
    for word in h {
        out.push_str(&format!("{:08x}", word));
    }
    out
}

fn cstr_to_string(ptr: *const c_char) -> Option<String> {
    if ptr.is_null() {
        return None;
    }
    unsafe { CStr::from_ptr(ptr).to_str().ok().map(|s| s.to_owned()) }
}

fn alloc_c_string(text: &str) -> *mut c_char {
    CString::new(text)
        .unwrap_or_else(|_| CString::new("").unwrap())
        .into_raw()
}

fn json_escape(input: &str) -> String {
    let mut out = String::with_capacity(input.len() + 4);
    for ch in input.chars() {
        match ch {
            '"' => out.push_str("\\\""),
            '\\' => out.push_str("\\\\"),
            '\n' => out.push_str("\\n"),
            '\r' => out.push_str("\\r"),
            '\t' => out.push_str("\\t"),
            c => out.push(c),
        }
    }
    out
}

fn should_ignore(rel: &str) -> bool {
    let norm = rel.replace('\\', "/");
    norm == VC_DIR
        || norm.starts_with(&format!("{}/", VC_DIR))
        || norm == "bin"
        || norm.starts_with("bin/")
        || norm == "obj"
        || norm.starts_with("obj/")
        || norm == ".git"
        || norm.starts_with(".git/")
}

fn collect_files(root: &Path, current: &Path, out: &mut BTreeMap<String, PathBuf>) -> std::io::Result<()> {
    for entry in fs::read_dir(current)? {
        let entry = entry?;
        let path = entry.path();
        let rel = path
            .strip_prefix(root)
            .unwrap_or(&path)
            .to_string_lossy()
            .replace('\\', "/");
        if should_ignore(&rel) {
            continue;
        }
        if path.is_dir() {
            collect_files(root, &path, out)?;
        } else if path.is_file() {
            out.insert(rel, path);
        }
    }
    Ok(())
}

fn read_head(vc_root: &Path) -> Option<String> {
    let content = fs::read_to_string(vc_root.join(HEAD_FILE)).ok()?;
    let trimmed = content.trim().to_string();
    if trimmed.is_empty() { None } else { Some(trimmed) }
}

fn read_commit_manifest(vc_root: &Path, commit_id: &str) -> Option<(u64, String, String, BTreeMap<String, String>)> {
    let text = fs::read_to_string(vc_root.join(COMMITS_DIR).join(format!("{}.manifest", commit_id))).ok()?;
    let mut timestamp = 0u64;
    let mut parent = String::new();
    let mut message = String::new();
    let mut files = BTreeMap::new();

    for line in text.lines() {
        if let Some(rest) = line.strip_prefix("TIMESTAMP ") {
            timestamp = rest.trim().parse().unwrap_or(0);
        } else if let Some(rest) = line.strip_prefix("PARENT ") {
            parent = rest.trim().to_string();
        } else if let Some(rest) = line.strip_prefix("MESSAGE ") {
            message = rest.to_string();
        } else if let Some(rest) = line.strip_prefix("FILE ") {
            if let Some((hash, rel)) = rest.split_once(' ') {
                files.insert(rel.to_string(), hash.to_string());
            }
        }
    }

    Some((timestamp, parent, message, files))
}

#[no_mangle]
pub extern "C" fn virgo_vc_init(repo_root: *const c_char) -> i32 {
    let Some(root_str) = cstr_to_string(repo_root) else { return -1; };
    let vc_root = Path::new(&root_str).join(VC_DIR);
    if fs::create_dir_all(vc_root.join(OBJECTS_DIR)).is_err() { return -2; }
    if fs::create_dir_all(vc_root.join(COMMITS_DIR)).is_err() { return -3; }
    let head = vc_root.join(HEAD_FILE);
    if !head.exists() && fs::write(head, "").is_err() { return -4; }
    0
}

#[no_mangle]
pub extern "C" fn virgo_vc_commit(
    repo_root: *const c_char,
    message: *const c_char,
    out_commit_id: *mut *mut c_char,
) -> i32 {
    let Some(root_str) = cstr_to_string(repo_root) else { return -1; };
    let msg = cstr_to_string(message).unwrap_or_else(|| "Commit".to_string());
    let root = Path::new(&root_str);
    let vc_root = root.join(VC_DIR);
    if !vc_root.exists() {
        return -2;
    }

    let mut files = BTreeMap::new();
    if collect_files(root, root, &mut files).is_err() {
        return -3;
    }

    let timestamp = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_secs())
        .unwrap_or(0);
    let parent = read_head(&vc_root).unwrap_or_default();

    let mut manifest = String::new();
    manifest.push_str(&format!("TIMESTAMP {}\n", timestamp));
    manifest.push_str(&format!("PARENT {}\n", parent));
    manifest.push_str(&format!("MESSAGE {}\n", msg.replace(['\r', '\n'], " ")));

    for (rel, full_path) in &files {
        let Ok(bytes) = fs::read(full_path) else { return -4; };
        let hash = sha256_bytes(&bytes);
        let obj_path = vc_root.join(OBJECTS_DIR).join(&hash);
        if !obj_path.exists() && fs::write(obj_path, &bytes).is_err() {
            return -5;
        }
        manifest.push_str(&format!("FILE {} {}\n", hash, rel));
    }

    let commit_id = sha256_bytes(manifest.as_bytes())[..16].to_string();
    let commit_path = vc_root.join(COMMITS_DIR).join(format!("{}.manifest", commit_id));
    if fs::write(commit_path, manifest).is_err() {
        return -6;
    }
    if fs::write(vc_root.join(HEAD_FILE), &commit_id).is_err() {
        return -7;
    }

    if !out_commit_id.is_null() {
        unsafe { *out_commit_id = alloc_c_string(&commit_id); }
    }
    0
}

#[no_mangle]
pub extern "C" fn virgo_vc_status(repo_root: *const c_char, out_json: *mut *mut c_char) -> i32 {
    let Some(root_str) = cstr_to_string(repo_root) else { return -1; };
    if out_json.is_null() { return -2; }
    let root = Path::new(&root_str);
    let vc_root = root.join(VC_DIR);
    if !vc_root.exists() { return -3; }

    let mut current_files = BTreeMap::new();
    if collect_files(root, root, &mut current_files).is_err() {
        return -4;
    }

    let head = read_head(&vc_root);
    let base_files = head
        .as_deref()
        .and_then(|id| read_commit_manifest(&vc_root, id))
        .map(|(_, _, _, f)| f)
        .unwrap_or_default();

    let mut added = Vec::new();
    let mut modified = Vec::new();
    let mut deleted = Vec::new();

    for (rel, full_path) in &current_files {
        let Ok(bytes) = fs::read(full_path) else { continue; };
        let hash = sha256_bytes(&bytes);
        match base_files.get(rel) {
            None => added.push(rel.clone()),
            Some(old_hash) if old_hash != &hash => modified.push(rel.clone()),
            _ => {}
        }
    }

    for rel in base_files.keys() {
        if !current_files.contains_key(rel) {
            deleted.push(rel.clone());
        }
    }

    let to_arr = |items: &[String]| -> String {
        let quoted: Vec<String> = items.iter().map(|s| format!("\"{}\"", json_escape(s))).collect();
        format!("[{}]", quoted.join(","))
    };

    let json = format!(
        "{{\"head\":\"{}\",\"added\":{},\"modified\":{},\"deleted\":{}}}",
        json_escape(head.as_deref().unwrap_or("")),
        to_arr(&added),
        to_arr(&modified),
        to_arr(&deleted)
    );

    unsafe { *out_json = alloc_c_string(&json); }
    0
}

#[no_mangle]
pub extern "C" fn virgo_vc_log(repo_root: *const c_char, out_json: *mut *mut c_char) -> i32 {
    let Some(root_str) = cstr_to_string(repo_root) else { return -1; };
    if out_json.is_null() { return -2; }
    let vc_root = Path::new(&root_str).join(VC_DIR);
    if !vc_root.exists() { return -3; }

    let mut entries = Vec::new();
    let mut cursor = read_head(&vc_root);
    let mut guard = 0;
    while let Some(id) = cursor {
        if guard > 1024 { break; }
        guard += 1;
        let Some((ts, parent, msg, files)) = read_commit_manifest(&vc_root, &id) else { break; };
        entries.push(format!(
            "{{\"id\":\"{}\",\"timestamp\":{},\"parent\":\"{}\",\"message\":\"{}\",\"fileCount\":{}}}",
            json_escape(&id),
            ts,
            json_escape(&parent),
            json_escape(&msg),
            files.len()
        ));
        cursor = if parent.is_empty() { None } else { Some(parent) };
    }

    let json = format!("[{}]", entries.join(","));
    unsafe { *out_json = alloc_c_string(&json); }
    0
}

#[no_mangle]
pub extern "C" fn virgo_vc_checkout(repo_root: *const c_char, commit_id: *const c_char) -> i32 {
    let Some(root_str) = cstr_to_string(repo_root) else { return -1; };
    let Some(id) = cstr_to_string(commit_id) else { return -2; };
    let root = Path::new(&root_str);
    let vc_root = root.join(VC_DIR);
    let Some((_, _, _, files)) = read_commit_manifest(&vc_root, &id) else { return -3; };

    for (rel, hash) in &files {
        let obj_path = vc_root.join(OBJECTS_DIR).join(hash);
        let Ok(bytes) = fs::read(obj_path) else { return -4; };
        let dest = root.join(rel);
        if let Some(parent) = dest.parent() {
            if fs::create_dir_all(parent).is_err() { return -5; }
        }
        if fs::write(dest, bytes).is_err() { return -6; }
    }

    if fs::write(vc_root.join(HEAD_FILE), &id).is_err() {
        return -7;
    }
    0
}

#[no_mangle]
pub extern "C" fn virgo_vc_free_string(ptr: *mut c_char) {
    if !ptr.is_null() {
        unsafe { drop(CString::from_raw(ptr)); }
    }
}
