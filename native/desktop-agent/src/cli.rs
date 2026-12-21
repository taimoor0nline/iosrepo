//! Local diagnostic companion; secrets are read only on stdin.
use robotics_engine::edge::desktop::{default_state_dir,DesktopRuntime};
use std::{io::{self,Read},path::{Path,PathBuf}};
use serde::Deserialize;
use uuid::Uuid;
#[derive(Deserialize)]
#[serde(rename_all="camelCase",deny_unknown_fields)]
struct Fixture {channel_id:Uuid,approved_revision:Uuid,value:f64}
fn stdin(max:usize)->Result<String,String>{
    let mut data=Vec::new();io::stdin().lock().take((max+1) as u64).read_to_end(&mut data).map_err(|_|"Cannot read input")?;
    if data.len()>max{return Err("Input exceeds limit".into())}String::from_utf8(data).map_err(|_|"Invalid input".into())
}
fn run()->Result<(),String>{
    let args:Vec<String>=std::env::args().collect();
    if args.len()!=2{return Err("Use discover, read-controller, status, enroll, sync, queue-fixture or collect-rtu; no credentials in arguments".into())}
    if args[1]=="discover" {
        println!("{}",serde_json::to_string(&axonforge_desktop_agent::devices::discover()).map_err(|_|"Cannot serialize inventory")?);
        return Ok(());
    }
    if args[1]=="read-controller" {
        let selector:axonforge_desktop_agent::controller::ControllerSelector=serde_json::from_str(&stdin(1024)?).map_err(|_|"Invalid controller selector")?;
        println!("{}",serde_json::to_string(&selector.observe()?).map_err(|_|"Cannot serialize controller report")?);
        return Ok(());
    }
    let root=std::env::var_os("AXONFORGE_DESKTOP_STATE_DIR").map(PathBuf::from).map(Ok).unwrap_or_else(default_state_dir)?;
    let runtime=DesktopRuntime::open(&root)?;
    let required=|key:&str|std::env::var(key).map_err(|_|format!("Set {key}"));
    match args[1].as_str(){
        "status"=>println!("{}",serde_json::to_string(&runtime.snapshot()?).map_err(|_|"Cannot serialize status")?),
        "enroll"=>{
            let origin=required("AXONFORGE_EDGE_ORIGIN")?;let key=required("AXONFORGE_EDGE_SIGNING_PUBLIC_KEY")?;
            let ca=std::env::var_os("AXONFORGE_EDGE_CA").map(PathBuf::from);
            runtime.enroll(&origin,Path::new(&key),ca.as_deref(),&stdin(128)?)?;println!("enrolled");
        },
        "sync"=>println!("{}",runtime.synchronize()?.label()),
        "collect-rtu"=>{
            let mapping:axonforge_desktop_agent::serial_collect::Mapping=serde_json::from_str(&stdin(4096)?).map_err(|_|"Invalid local RTU mapping")?;
            mapping.collect(&runtime)?;println!("collected 1");
        },
        "queue-fixture"=>{let sample:Fixture=serde_json::from_str(&stdin(4096)?).map_err(|_|"Invalid fixture envelope")?;
            runtime.queue_fixture(sample.channel_id,sample.approved_revision,sample.value)?;println!("queued");},
        _=>return Err("Unknown local diagnostic command".into())
    }
    Ok(())
}
fn main(){if let Err(e)=run(){eprintln!("{e}");std::process::exit(1)}}
