//! OS-specific local-state protection. Unix keeps the service-account permission
//! model; Windows seals durable state to the signed-in OS user using DPAPI.
use std::{fs::{self, DirBuilder, File, OpenOptions}, io::Read, path::Path};
#[cfg(unix)]
use std::os::unix::fs::{DirBuilderExt, OpenOptionsExt, PermissionsExt};
#[cfg(windows)]
use std::os::windows::fs::MetadataExt;

pub const MAX_SEAL_OVERHEAD: usize = 16384;
#[cfg(unix)]
pub const STATE_FILE: &str = "state.json";
#[cfg(windows)]
pub const STATE_FILE: &str = "state.dpapi";
#[cfg(unix)]
pub const ARCHIVE_EXTENSION: &str = "json";
#[cfg(windows)]
pub const ARCHIVE_EXTENSION: &str = "dpapi";

pub fn private_directory(path: &Path) -> Result<(), &'static str> {
    if !path.exists() {
        let mut builder = DirBuilder::new();
        #[cfg(unix)]
        builder.mode(0o700);
        builder.create(path).map_err(|_| "Cannot create private directory")?;
    }
    let m = fs::symlink_metadata(path).map_err(|_| "Cannot inspect directory")?;
    if !m.is_dir() || !safe_metadata(&m) { return Err("State directory must be private and not a link"); }
    Ok(())
}
pub fn private_file(path: &Path) -> Result<(), &'static str> {
    let m = fs::symlink_metadata(path).map_err(|_| "Cannot inspect state file")?;
    if !m.is_file() || !safe_metadata(&m) { return Err("State file must be private and not a link"); }
    Ok(())
}
#[cfg(unix)]
fn safe_metadata(m: &fs::Metadata) -> bool { !m.file_type().is_symlink() && m.permissions().mode() & 0o077 == 0 }
#[cfg(windows)]
fn safe_metadata(m: &fs::Metadata) -> bool { !m.file_type().is_symlink() && m.file_attributes() & 0x400 == 0 } // reject reparse points
pub fn private_options() -> OpenOptions {
    let mut options = OpenOptions::new();
    #[cfg(unix)]
    options.mode(0o600);
    options
}
pub fn read_state(path: &Path, max: usize) -> Result<Vec<u8>, &'static str> {
    private_file(path)?;
    let mut bytes = Vec::new();
    File::open(path).map_err(|_| "Cannot open state")?.take((max + MAX_SEAL_OVERHEAD + 1) as u64)
        .read_to_end(&mut bytes).map_err(|_| "Cannot read state")?;
    if bytes.len() > max + MAX_SEAL_OVERHEAD { return Err("Invalid state size"); }
    let plain = unseal(&bytes)?;
    if plain.len() > max {return Err("Invalid state size");}
    Ok(plain)
}
#[cfg(unix)]
pub fn sync_directory(path: &Path) -> Result<(), &'static str> {
    File::open(path).and_then(|d| d.sync_all()).map_err(|_| "Cannot persist directory")
}
#[cfg(windows)]
pub fn sync_directory(_path: &Path) -> Result<(), &'static str> {
    // replace() requests write-through from Windows following an explicit file flush.
    Ok(())
}
#[cfg(unix)]
pub fn replace(from: &Path, to: &Path) -> Result<(), &'static str> {
    fs::rename(from,to).map_err(|_| "Cannot replace state")
}
#[cfg(unix)]
pub fn seal(bytes: &[u8]) -> Result<Vec<u8>, &'static str> { Ok(bytes.to_vec()) }
#[cfg(unix)]
fn unseal(bytes: &[u8]) -> Result<Vec<u8>, &'static str> { Ok(bytes.to_vec()) }

#[cfg(windows)]
mod windows {
    use std::{ffi::c_void, os::windows::ffi::OsStrExt, path::Path, ptr};
    #[repr(C)]
    struct Blob { size: u32, data: *mut u8 }
    #[link(name="crypt32")]
    extern "system" {
        fn CryptProtectData(input: *const Blob, description: *const u16, entropy: *const Blob, reserved: *mut c_void, prompt: *const c_void, flags: u32, output: *mut Blob) -> i32;
        fn CryptUnprotectData(input: *const Blob, description: *mut *mut u16, entropy: *const Blob, reserved: *mut c_void, prompt: *const c_void, flags: u32, output: *mut Blob) -> i32;
    }
    #[link(name="kernel32")]
    extern "system" {
        fn LocalFree(memory: *mut c_void) -> *mut c_void;
        fn MoveFileExW(existing: *const u16, new_name: *const u16, flags: u32) -> i32;
    }
    pub(super) fn transform(bytes: &[u8], protect: bool) -> Result<Vec<u8>, &'static str> {
        let input = Blob {size: u32::try_from(bytes.len()).map_err(|_| "State too large")?, data: bytes.as_ptr() as *mut u8};
        let mut output = Blob {size: 0, data: ptr::null_mut()};
        // The synchronous Windows APIs only read the input. Successful output
        // belongs to LocalAlloc and must be released even if its length is invalid.
        unsafe {
            let ok = if protect {
                CryptProtectData(&input,ptr::null(),ptr::null(),ptr::null_mut(),ptr::null(),1,&mut output)
            } else {
                CryptUnprotectData(&input,ptr::null_mut(),ptr::null(),ptr::null_mut(),ptr::null(),1,&mut output)
            };
            if ok == 0 {return Err("Windows user-state protection failed");}
            let result = if output.data.is_null() || output.size as usize > bytes.len().saturating_add(super::MAX_SEAL_OVERHEAD) {
                Err("Invalid protected state length")
            } else {
                Ok(std::slice::from_raw_parts(output.data,output.size as usize).to_vec())
            };
            if !output.data.is_null() { LocalFree(output.data.cast()); }
            result
        }
    }
    pub(super) fn replace(from: &Path, to: &Path) -> Result<(), &'static str> {
        let from:Vec<u16>=from.as_os_str().encode_wide().chain(Some(0)).collect();
        let to:Vec<u16>=to.as_os_str().encode_wide().chain(Some(0)).collect();
        // Both paths are in the same private application directory. REPLACE_EXISTING | WRITE_THROUGH.
        if unsafe { MoveFileExW(from.as_ptr(),to.as_ptr(),0x1|0x8) } == 0 {Err("Cannot replace protected state")} else {Ok(())}
    }
}
#[cfg(windows)]
pub fn seal(bytes: &[u8]) -> Result<Vec<u8>, &'static str> {windows::transform(bytes,true)}
#[cfg(windows)]
fn unseal(bytes: &[u8]) -> Result<Vec<u8>, &'static str> {windows::transform(bytes,false)}
#[cfg(windows)]
pub fn replace(from: &Path,to: &Path)->Result<(),&'static str>{windows::replace(from,to)}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn protected_state_round_trip() {
        let data=b"fixture state secret ad_test";
        let encoded=seal(data).unwrap();
        #[cfg(windows)]
        assert!(!encoded.windows(data.len()).any(|v|v==data));
        assert_eq!(unseal(&encoded).unwrap(),data);
        #[cfg(windows)]
        {
            let mut corrupt=encoded;
            let last=corrupt.len()-1;
            corrupt[last]^=1;
            assert!(unseal(&corrupt).is_err());
        }
    }
}
