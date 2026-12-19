use axum::{http::StatusCode, routing::post, Json, Router};
use robotics_engine::{forward, Arm, Position};

async fn calculate(Json(arm): Json<Arm>) -> Result<Json<Position>, (StatusCode, &'static str)> {
    forward(&arm).map(Json).map_err(|e| (StatusCode::BAD_REQUEST, e))
}

#[tokio::main]
async fn main() -> Result<(), Box<dyn std::error::Error>> {
    let listener = tokio::net::TcpListener::bind("127.0.0.1:5081").await?;
    axum::serve(listener, Router::new().route("/kinematics/forward", post(calculate))).await?;
    Ok(())
}
