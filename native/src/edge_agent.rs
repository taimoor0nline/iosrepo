#[cfg(unix)]
fn run()->Result<(),String>{
    use std::{env,fs,io::{self, BufRead, Read},path::PathBuf,thread,time::Duration};
    use p256::{ecdsa::VerifyingKey,pkcs8::DecodePublicKey};
    use robotics_engine::edge::{client::EdgeClient,state::{cycle,State,Store,Outcome}};
    let command=env::args().nth(1).ok_or("Use enroll, once or run")?;
    if env::args().len()!=2{return Err("Use enroll, once or run; credentials are never command arguments".into())}
    let required=|name:&str|env::var(name).map_err(|_|format!("Set {name}"));
    let root=PathBuf::from(required("AXONFORGE_EDGE_STATE_DIR")?);
    let store=Store::open(&root)?;
    let pem=fs::read_to_string(required("AXONFORGE_EDGE_SIGNING_PUBLIC_KEY")?).map_err(|_|"Cannot read pinned signing key")?;
    let pin=VerifyingKey::from_public_key_pem(&pem).map_err(|_|"Invalid pinned P-256 public key")?;
    let ca=env::var_os("AXONFORGE_EDGE_CA").map(fs::read).transpose().map_err(|_|"Cannot read CA certificate")?;
    if command=="enroll"{
        if store.read()?.is_some_and(|s|!s.revoked()) {return Err("A live enrollment already exists; revoke it before re-enrolling".into())}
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
    if command!="once" && command!="run"{return Err("Use enroll, once or run".into())}
    let mut state=store.read()?.ok_or("Enroll gateway before running")?;
    let client=EdgeClient::new(&state.origin,ca.as_deref())?;
    loop{
        let outcome=cycle(&store,&mut state,&client,&pin)?;
        println!("{}",outcome.label());
        if command=="once" || outcome==Outcome::Revoked{break}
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
