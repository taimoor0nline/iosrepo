use axum::{http::StatusCode, routing::post, Json, Router};
use robotics_engine::{forward, Arm, Position};

async fn calculate(Json(arm): Json<Arm>) -> Result<Json<Position>, (StatusCode, &'static str)> {
    forward(&arm).map(Json).map_err(|e| (StatusCode::BAD_REQUEST, e))
}

#[tokio::main]
async fn main() -> Result<(), Box<dyn std::error::Error>> {
    // Explicit deployment bind; default remains local-only. Never publish this unauthenticated engine.
    let bind=std::env::var("ROBOTICS_ENGINE_BIND").unwrap_or_else(|_|"127.0.0.1:5081".to_owned());
    let listener = tokio::net::TcpListener::bind(bind.parse::<std::net::SocketAddr>()?).await?;
    axum::serve(listener, Router::new().route("/kinematics/forward", post(calculate))).await?;
    Ok(())
}
