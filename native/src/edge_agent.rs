#[cfg(unix)]
fn run()->Result<(),String>{
    use std::{env,fs,io::{self, BufRead, Read},path::PathBuf,thread,time::Duration};
    use p256::{ecdsa::VerifyingKey,pkcs8::DecodePublicKey};
    use robotics_engine::edge::{client::EdgeClient,connectors::{Connectors,CollectionReport,WindowFailure},observations::Sample,state::{cycle,State,Store,Outcome}};
    fn print_collection(report:&CollectionReport){
        println!("collected {}",report.collected);
        for failure in &report.failures{
            eprintln!("collection-failed {} {}: {}",failure.protocol,failure.source_ref,failure.reason);
        }
    }
    let command=env::args().nth(1).ok_or("Use enroll, queue, queue-status, queue-quarantine, queue-configure, verify-artifact, collect, once or run")?;
    if env::args().len()!=2{return Err("Use enroll, queue, queue-status, queue-quarantine, queue-configure, verify-artifact, collect, once or run; credentials are never command arguments".into())}
    let required=|name:&str|env::var(name).map_err(|_|format!("Set {name}"));
    if command=="verify-artifact" {
        // Use a separately pinned release key; do not reuse gateway configuration authority.
        let bounded=|path:&str,max:u64|->Result<Vec<u8>,String>{
            let path=PathBuf::from(path);
            let meta=fs::symlink_metadata(&path).map_err(|_|"Cannot inspect artifact manifest/key")?;
            if !path.is_absolute()||!meta.is_file()||meta.len()>max{return Err("Manifest/key must be a bounded regular file".into())}
            let mut data=Vec::new();fs::File::open(path).map_err(|_|"Cannot open manifest/key")?.take(max+1).read_to_end(&mut data).map_err(|_|"Cannot read manifest/key")?;
            if data.len() as u64>max{return Err("Manifest/key exceeds size limit".into())}Ok(data)
        };
        let pem=bounded(&required("AXONFORGE_RELEASE_PUBLIC_KEY")?,4096)?;
        let pem=std::str::from_utf8(&pem).map_err(|_|"Invalid release public key encoding")?;
        let pin=VerifyingKey::from_public_key_pem(pem).map_err(|_|"Invalid pinned release P-256 public key")?;
        let signed:robotics_engine::edge::artifacts::SignedArtifact=serde_json::from_slice(&bounded(&required("AXONFORGE_ARTIFACT_MANIFEST")?,8192)?).map_err(|_|"Invalid signed artifact manifest")?;
        let target=required("AXONFORGE_ARTIFACT_TARGET")?;
        let minimum=required("AXONFORGE_MINIMUM_RELEASE_SEQUENCE")?.parse::<u64>().map_err(|_|"Invalid release sequence floor")?;
        let artifact_path=PathBuf::from(required("AXONFORGE_ARTIFACT_FILE")?);
        if !artifact_path.is_absolute()||!fs::symlink_metadata(&artifact_path).map_err(|_|"Cannot inspect artifact")?.is_file(){return Err("Artifact must be a regular local file".into())}
        let artifact=fs::File::open(artifact_path).map_err(|_|"Cannot open artifact")?;
        let result=robotics_engine::edge::artifacts::verify_artifact(signed,&pin,&target,minimum,jiff::Timestamp::now(),artifact)?;
        println!("{}",serde_json::to_string(&result).map_err(|_|"Cannot serialize verified manifest")?);
        return Ok(())
    }
    let root=PathBuf::from(required("AXONFORGE_EDGE_STATE_DIR")?);
    let store=Store::open(&root)?;
    if matches!(command.as_str(),"queue-status"|"queue-quarantine"|"queue-configure") {
        let mut state=store.read()?.ok_or("Enroll gateway before inspection")?;
        if command=="queue-status" {println!("{}",state.queue_status());return Ok(())}
        if command=="queue-configure" {
            let limit=required("AXONFORGE_EDGE_QUEUE_LIMIT")?.parse::<usize>().map_err(|_|"Invalid queue capacity")?;
            state.set_queue_limit(&store,limit)?;
            println!("queue-configured");return Ok(())
        }
        #[derive(serde::Deserialize)]
        #[serde(rename_all="camelCase",deny_unknown_fields)]
        struct Review {sequence:u64,reason_reference:String}
        let mut input=Vec::new();
        io::stdin().lock().take(4097).read_to_end(&mut input).map_err(|_|"Cannot read review request")?;
        if input.len()>4096{return Err("Review request too large".into())}
        let request:Review=serde_json::from_slice(&input).map_err(|_|"Invalid review request")?;
        state.quarantine(&store,request.sequence,&request.reason_reference)?;
        println!("quarantined");return Ok(())
    }
    let pem=fs::read_to_string(required("AXONFORGE_EDGE_SIGNING_PUBLIC_KEY")?).map_err(|_|"Cannot read pinned signing key")?;
    let pin=VerifyingKey::from_public_key_pem(&pem).map_err(|_|"Invalid pinned P-256 public key")?;
    let ca=env::var_os("AXONFORGE_EDGE_CA").map(fs::read).transpose().map_err(|_|"Cannot read CA certificate")?;
    if command=="enroll"{
        if let Some(prior)=store.read()? {
            if !prior.revoked() {return Err("A live enrollment already exists; revoke it before re-enrolling".into())}
            if prior.pending_count()>0 {return Err("Revoked gateway has retained observations; archive the private state for operator review before re-enrolling".into())}
        }
        let origin=required("AXONFORGE_EDGE_ORIGIN")?;
        let client=EdgeClient::new(&origin,ca.as_deref())?;
        let mut code=String::new();
        // Consume the one-time secret from standard input, never args, URLs or logs.
        io::stdin().lock().take(128).read_line(&mut code).map_err(|_|"Cannot read enrollment code")?;
        let device=client.enroll(code.trim()).map_err(|_|"Enrollment was not accepted")?;
        let state=State::enrolled(origin,device.identity,device.device_token);
        store.save(&state)?;
        println!("enrolled");
        return Ok(())
    }
    let mut state=store.read()?.ok_or("Enroll gateway before running")?;
    if command=="queue" {
        let mut input=Vec::new();
        io::stdin().lock().take(4097).read_to_end(&mut input).map_err(|_|"Cannot read local sample")?;
        if input.len()>4096 {return Err("Observation envelope too large".into());}
        let sample: Sample=serde_json::from_slice(&input).map_err(|_|"Invalid observation envelope")?;
        state.enqueue(&store,&pin,sample)?;
        println!("queued");
        return Ok(());
    }
    let connectors=if command=="collect" || command=="run" {
        env::var_os("AXONFORGE_EDGE_CONNECTORS").map(|p|Connectors::load(&PathBuf::from(p))).transpose()?
    } else { None };
    if command=="collect" {
        let report=connectors.as_ref().ok_or("Configure local connectors")?.collect(&store,&mut state,&pin)?;
        print_collection(&report);
        if !report.failures.is_empty(){return Err("One or more source collections failed".into())}
        return Ok(());
    }
    if command!="once" && command!="run"{return Err("Use enroll, queue, queue-status, queue-quarantine, queue-configure, verify-artifact, collect, once or run".into())}
    let client=EdgeClient::new(&state.origin,ca.as_deref())?;
    let mut persistent=connectors.as_ref().map(Connectors::persistent).transpose()?;
    loop{
        let outcome=cycle(&store,&mut state,&client,&pin)?;
        println!("{}",outcome.label());
        if command=="once" || outcome==Outcome::Revoked{break}
        if let Some(config)=&mut persistent {
            if matches!(outcome,Outcome::Online|Outcome::Offline|Outcome::QueueBlocked) &&
                state.collection_channels(&pin).is_ok(){
                let started=std::time::Instant::now();
                match config.window(&store,&mut state,&pin,Duration::from_secs(30)) {
                    Ok(report)=>print_collection(&report),
                    Err(WindowFailure::Authorization(_))=>{
                        eprintln!("collection-unavailable");
                        thread::sleep(Duration::from_secs(30).saturating_sub(started.elapsed()));
                    }
                    Err(WindowFailure::Global(error))=>return Err(error.into()),
                }
                continue;
            }
            config.stop();
        }
        // Server contract uses 30s. Connection failures are bounded and never spin.
        thread::sleep(Duration::from_secs(30));
    }
    Ok(())
}
#[cfg(unix)]
fn main(){
    if let Err(error)=run(){eprintln!("{error}");std::process::exit(1)}
}
#[cfg(not(unix))]
fn main(){
    eprintln!("The edge agent currently requires a Unix gateway with private state file permissions.");
    std::process::exit(1);
}
