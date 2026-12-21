#![cfg_attr(target_os = "windows", windows_subsystem = "windows")]
use eframe::egui;
use axonforge_desktop_agent::devices::{discover,Inventory};
use robotics_engine::edge::desktop::{default_state_dir, DesktopRuntime, DesktopSnapshot};
use std::{path::PathBuf, sync::{mpsc, Arc, atomic::{AtomicBool, Ordering}}, thread, time::{Duration, Instant}};
use uuid::Uuid;

enum Work {
    Enroll {origin:String,key:PathBuf,ca:Option<PathBuf>,code:String},
    Sync,
    Queue {id:Uuid,revision:Uuid,value:f64},
    Archive {sequence:u64,reference:String},
}
struct Reply { snapshot:Option<DesktopSnapshot>, message:String, error:bool, sync:bool }
fn worker(root:PathBuf, receive:mpsc::Receiver<Work>, send:mpsc::Sender<Reply>, ctx:egui::Context) {
    let respond=|reply:Reply| {let _=send.send(reply);ctx.request_repaint();};
    let runtime=match DesktopRuntime::open(&root) {
        Ok(v)=>v,
        Err(e)=>{respond(Reply{snapshot:None,message:e.into(),error:true,sync:false});return;}
    };
    let snapshot=runtime.snapshot();
    match snapshot {
        Ok(s)=>respond(Reply{snapshot:Some(s),message:"Local state loaded".into(),error:false,sync:false}),
        Err(e)=>{respond(Reply{snapshot:None,message:e.into(),error:true,sync:false});return;}
    }
    for work in receive {
        let sync=matches!(&work,Work::Sync);
        let outcome=match work {
            Work::Enroll{origin,key,ca,mut code}=>{
                let result=runtime.enroll(&origin,&key,ca.as_deref(),&code);
                code.clear();
                result.map(|_|"Enrollment saved. Synchronize to obtain approved fixture channels.".to_owned())
            },
            Work::Sync=>runtime.synchronize().map(|result|format!("Gateway status: {}",result.label())),
            Work::Queue{id,revision,value}=>runtime.queue_fixture(id,revision,value).map(|_|"Simulated observation queued".into()),
            Work::Archive{sequence,reference}=>runtime.quarantine(sequence,&reference).map(|_|"Observation archived locally".into()),
        };
        let (message,error)=match outcome {Ok(v)=>(v,false),Err(e)=>(e.into(),true)};
        let snapshot=match runtime.snapshot(){Ok(s)=>Some(s),Err(e)=>{respond(Reply{snapshot:None,message:e.into(),error:true,sync});return;}};
        respond(Reply{snapshot,message,error,sync});
    }
}

struct DesktopApp {
    send:mpsc::Sender<Work>,receive:mpsc::Receiver<Reply>,snapshot:Option<DesktopSnapshot>,
    origin:String,key:String,ca:String,code:String,value:String,selected:Option<Uuid>,sequence:String,reference:String,
    inventory:Option<Inventory>, discovery:Option<mpsc::Receiver<Inventory>>,
    busy:bool,auto_sync:bool,message:String,error:bool,next_sync:Instant,smoke:Option<Arc<AtomicBool>>,smoke_frames:u8,
}
impl DesktopApp {
    fn new(ctx:&egui::Context,root:PathBuf,smoke:Option<Arc<AtomicBool>>)->Self {
        let (send,rx)=mpsc::channel();
        let (tx,receive)=mpsc::channel();
        let context=ctx.clone();
        thread::spawn(move||worker(root,rx,tx,context));
        ctx.set_visuals(egui::Visuals::light());
        Self{send,receive,snapshot:None,origin:String::new(),key:String::new(),ca:String::new(),code:String::new(),value:String::new(),selected:None,
            sequence:String::new(),reference:String::new(),inventory:None,discovery:None,busy:true,auto_sync:false,message:"Loading local state…".into(),error:false,
            next_sync:Instant::now(),smoke,smoke_frames:0}
    }
    fn submit(&mut self,work:Work) {
        if self.busy{return;}
        if self.send.send(work).is_ok(){self.busy=true;self.error=false;self.message="Working…".into();}
        else {self.error=true;self.message="Local worker unavailable. Close and restart the app.".into();}
    }
    fn poll(&mut self){
        while let Ok(reply)=self.receive.try_recv(){
            self.snapshot=reply.snapshot;
            self.message=reply.message;
            self.error=reply.error;
            self.busy=false;
            if reply.sync {self.next_sync=Instant::now()+Duration::from_secs(30);}
            if self.snapshot.as_ref().is_some_and(|s|s.revoked){self.auto_sync=false;}
        }
    }
}
impl eframe::App for DesktopApp {
    fn logic(&mut self,ctx:&egui::Context,_frame:&mut eframe::Frame) {
        self.poll();
        if let Some(rx)=&self.discovery {
            match rx.try_recv(){
                Ok(inventory)=>{self.inventory=Some(inventory);self.discovery=None;},
                Err(mpsc::TryRecvError::Disconnected)=>{self.inventory=None;self.discovery=None;self.message="Local discovery unavailable".into();self.error=true;},
                Err(mpsc::TryRecvError::Empty)=>ctx.request_repaint_after(Duration::from_millis(200)),
            }
        }
        if self.auto_sync&&!self.busy&&self.snapshot.as_ref().is_some_and(|s|s.identity.is_some()&&!s.revoked)&&Instant::now()>=self.next_sync {
            self.submit(Work::Sync);
        }
        if self.auto_sync {ctx.request_repaint_after(Duration::from_secs(1));}
    }
    fn ui(&mut self,ui:&mut egui::Ui,_frame:&mut eframe::Frame) {
        let ctx=ui.ctx().clone();
        egui::CentralPanel::default().show(ui,|ui|{
            egui::ScrollArea::vertical().show(ui,|ui|{
                ui.add_space(8.0);
                ui.heading("AxonForge Desktop Agent");
                ui.label("Local simulator input • read-only gateway connection");
                ui.separator();
                if self.error {ui.colored_label(egui::Color32::from_rgb(163,34,34),&self.message);}
                else {ui.label(&self.message);}
                if self.busy {ui.spinner();}
                ui.add_space(8.0);

                ui.horizontal(|ui|{
                    ui.heading("Local devices");
                    if ui.add_enabled(self.discovery.is_none(),egui::Button::new("Refresh")).clicked(){
                        let (tx,rx)=mpsc::channel();
                        self.discovery=Some(rx);
                        self.inventory=None;
                        let ctx=ctx.clone();
                        thread::spawn(move||{let _=tx.send(discover());ctx.request_repaint();});
                    }
                    if self.discovery.is_some(){ui.spinner();}
                });
                if let Some(inventory)=&self.inventory {
                    if !inventory.hid_available {ui.label("HID discovery unavailable");}
                    if !inventory.serial_available {ui.label("Serial discovery unavailable");}
                    if inventory.devices.is_empty() {ui.label("No supported device interfaces reported");}
                    if inventory.truncated {ui.label("Inventory limit reached");}
                    if !inventory.devices.is_empty(){
                        egui::Grid::new("local-devices").striped(true).num_columns(4).show(ui,|ui|{
                            ui.strong("Device");ui.strong("Type");ui.strong("Transport");ui.strong("VID:PID");ui.end_row();
                            for device in &inventory.devices{
                                ui.label(&device.name);ui.label(device.kind);ui.label(device.transport);ui.label(device.product_code.as_deref().unwrap_or("—"));ui.end_row();
                            }
                        });
                    }
                    ui.label("Discovery only — no device connection or control.");
                }
                ui.separator();
                let enrolled=self.snapshot.as_ref().is_some_and(|s|s.identity.is_some()&&!s.revoked);
                if self.snapshot.is_none() {
                    if !self.busy {ui.label("Close the app, resolve the local state issue and restart.");}
                    return;
                }
                if !enrolled {
                    ui.heading("Enrollment");
                    ui.label("Use a gateway enrollment code and the deployment's trusted signing public key.");
                    ui.add_enabled_ui(!self.busy,|ui|{
                        egui::Grid::new("enrollment").num_columns(2).spacing([16.0,8.0]).show(ui,|ui|{
                            ui.label("HTTPS server origin");ui.add(egui::TextEdit::singleline(&mut self.origin).hint_text("https://axonforge.example").desired_width(380.0));ui.end_row();
                            ui.label("Signing public key (PEM)");ui.add(egui::TextEdit::singleline(&mut self.key).hint_text("Absolute file path").desired_width(380.0));ui.end_row();
                            ui.label("Private CA (optional)");ui.add(egui::TextEdit::singleline(&mut self.ca).hint_text("Absolute PEM file path").desired_width(380.0));ui.end_row();
                            ui.label("One-time enrollment code");ui.add(egui::TextEdit::singleline(&mut self.code).password(true).desired_width(380.0));ui.end_row();
                        });
                        if ui.add_enabled(!self.origin.is_empty()&&!self.key.is_empty()&&!self.code.is_empty(),egui::Button::new("Enroll")).clicked(){
                            let work=Work::Enroll{origin:self.origin.trim().to_owned(),key:PathBuf::from(self.key.trim()),ca:if self.ca.trim().is_empty(){None}else{Some(PathBuf::from(self.ca.trim()))},code:std::mem::take(&mut self.code)};
                            self.submit(work);
                        }
                    });
                }
                if let Some(s)=self.snapshot.as_ref() {
                    if let Some(identity)=&s.identity {
                        ui.add_space(8.0);
                        ui.heading("Connection");
                        egui::Grid::new("identity").striped(true).num_columns(2).show(ui,|ui|{
                            ui.label("Server");ui.label(s.origin.as_deref().unwrap_or("—"));ui.end_row();
                            ui.label("Gateway");ui.label(identity.device_id.to_string());ui.end_row();
                            ui.label("Workspace");ui.label(identity.workspace_id.to_string());ui.end_row();
                            ui.label("Enrollment");ui.label(if s.revoked {"Revoked"}else{"Enrolled"});ui.end_row();
                            ui.label("Generation");ui.label(identity.generation.to_string());ui.end_row();
                        });
                    }
                }
                if enrolled {
                    let mut sync=false;
                    ui.horizontal(|ui|{
                        sync=ui.add_enabled(!self.busy,egui::Button::new("Synchronize now")).clicked();
                        ui.checkbox(&mut self.auto_sync,"Synchronize every 30 seconds");
                    });
                    if sync {self.submit(Work::Sync);}
                }
                let queue=self.snapshot.as_ref().and_then(|s|s.queue.clone());
                if let Some(queue)=queue {
                    ui.separator();
                    ui.heading("Durable observation queue");
                    ui.label(format!("Pending: {} / {}    Blocked: {}",queue["pending"],queue["capacity"],queue["blocked"]));
                    if queue["blocked"].as_bool()==Some(true)||queue["revoked"].as_bool()==Some(true) {
                        ui.label("Archived samples remain in local protected state for operator review.");
                        if let Some(reviewable)=queue["reviewable"].as_array(){
                            egui::Grid::new("reviewable").striped(true).show(ui,|ui|{
                                ui.strong("Sequence");ui.strong("Channel");ui.strong("Observed");ui.end_row();
                                for sample in reviewable {
                                    ui.label(sample["sequence"].to_string());ui.label(sample["channelId"].as_str().unwrap_or("—"));ui.label(sample["observedAt"].as_str().unwrap_or("—"));ui.end_row();
                                }
                            });
                        }
                        let mut archive=false;
                        ui.add_enabled_ui(!self.busy,|ui|{
                            ui.horizontal(|ui|{ui.label("Sequence");ui.add(egui::TextEdit::singleline(&mut self.sequence).desired_width(100.0));});
                            ui.horizontal(|ui|{ui.label("Review reference");ui.add(egui::TextEdit::singleline(&mut self.reference).desired_width(300.0));});
                            archive=ui.button("Archive reviewed sample").clicked();
                        });
                        if archive {
                            match self.sequence.parse(){Ok(sequence)=>self.submit(Work::Archive{sequence,reference:self.reference.clone()}),Err(_)=>{self.message="Enter a reviewable sequence number".into();self.error=true;}}
                        }
                    }
                }
                if enrolled {
                    ui.separator();ui.heading("Simulated observations");
                    ui.label("Only server-approved fixture channels are available. No physical measurements or machine commands are generated.");
                    let channels=self.snapshot.as_ref().map(|s|s.fixture_channels.as_slice()).unwrap_or_default();
                    if channels.is_empty(){ui.label("No approved fixture channels in a valid signed configuration. Synchronize first.");}
                    else {
                        if !channels.iter().any(|c|Some(c.id)==self.selected){self.selected=Some(channels[0].id);}
                        let selected=channels.iter().find(|c|Some(c.id)==self.selected);
                        let name=selected.map(|c|format!("{} ({})",c.source_ref,c.unit)).unwrap_or_default();
                        let mut queue_sample=false;
                        ui.add_enabled_ui(!self.busy,|ui|{
                            egui::ComboBox::from_id_salt("fixture-channel").selected_text(name).show_ui(ui,|ui|{
                                for c in channels {ui.selectable_value(&mut self.selected,Some(c.id),format!("{} ({})",c.source_ref,c.unit));}
                            });
                            ui.horizontal(|ui|{ui.label("Simulated value");ui.add(egui::TextEdit::singleline(&mut self.value).desired_width(180.0));});
                            queue_sample=ui.button("Queue simulated sample").clicked();
                        });
                        let target=channels.iter().find(|c|Some(c.id)==self.selected).map(|c|(c.id,c.approved_revision));
                        if queue_sample {
                            if let (Some((id,revision)),Ok(value))=(target,self.value.parse::<f64>()) {
                                self.submit(Work::Queue{id,revision,value});
                            } else {self.message="Select a fixture channel and enter a finite value".into();self.error=true;}
                        }
                    }
                }
            });
        });
        if let Some(smoke)=&self.smoke {
            if !self.busy {
                self.smoke_frames+=1;
                if self.smoke_frames>=3 {
                    smoke.store(self.snapshot.is_some()&&!self.error,Ordering::SeqCst);
                    ctx.send_viewport_cmd(egui::ViewportCommand::Close);
                } else {ctx.request_repaint();}
            }
        }
    }
}
fn main()->eframe::Result<()>{
    let smoke=std::env::args().nth(1).as_deref()==Some("--ui-smoke");
    let outcome=Arc::new(AtomicBool::new(false));
    let root=if smoke {
        std::env::temp_dir().join(format!("axonforge-desktop-ui-{}",std::process::id()))
    } else {
        default_state_dir().unwrap_or_else(|e|{eprintln!("{e}");std::process::exit(1)})
    };
    let marker=smoke.then(||outcome.clone());
    let options=eframe::NativeOptions{viewport:egui::ViewportBuilder::default().with_inner_size([760.0,740.0]).with_min_inner_size([620.0,460.0]),..Default::default()};
    let app_root=root.clone();
    let result=eframe::run_native("AxonForge Desktop Agent",options,Box::new(move|cc|Ok(Box::new(DesktopApp::new(&cc.egui_ctx,app_root,marker)))));
    if smoke {let _=std::fs::remove_dir_all(root);if !outcome.load(Ordering::SeqCst){std::process::exit(1);}}
    result
}
