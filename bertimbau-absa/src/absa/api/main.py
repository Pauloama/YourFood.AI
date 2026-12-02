"""FastAPI application entry point for ABSA service."""

from __future__ import annotations

import os
import time
import uuid
from contextlib import asynccontextmanager
from typing import AsyncIterator

from fastapi import FastAPI, Request, Response
from fastapi.middleware.cors import CORSMiddleware
from fastapi.responses import JSONResponse

from ..logging_config import get_logger, setup_logging
from .dependencies import (
    get_api_config,
    metrics_store,
    reload_models_from_disk,
    set_pipeline,
)
from .routes import router

logger = get_logger(__name__)


@asynccontextmanager
async def lifespan(app: FastAPI) -> AsyncIterator[None]:
    """Lifespan context manager: loads models on startup once."""
    config = get_api_config()
    setup_logging(level=config.log_level, log_full_text=config.log_full_text)

    loaded = reload_models_from_disk()
    if not loaded:
        logger.warning(
            "model_artifacts_not_found_startup",
            msg="API started without models loaded. Returning 503 until models exist.",
        )

    yield

    logger.info("app_shutdown")
    set_pipeline(None)


def create_app() -> FastAPI:
    """Create and configure FastAPI application."""
    app = FastAPI(
        title="BERTimbau ABSA API",
        description="Aspect-Based Sentiment Analysis for Food Reviews in Brazilian Portuguese",
        version="0.1.0",
        lifespan=lifespan,
    )

    raw_origins = os.environ.get(
        "ABSA_ALLOWED_ORIGINS",
        "http://localhost:5000,http://localhost:5173,http://localhost:5174",
    )
    allowed_origins = [o.strip() for o in raw_origins.split(",") if o.strip()]

    app.add_middleware(
        CORSMiddleware,
        allow_origins=allowed_origins,
        allow_credentials=False,
        allow_methods=["GET", "POST"],
        allow_headers=["Authorization", "Content-Type", "X-Correlation-ID", "X-Admin-Key"],
    )

    @app.middleware("http")
    async def correlation_id_middleware(request: Request, call_next):
        corr_id = request.headers.get("X-Correlation-ID", str(uuid.uuid4()))
        request.state.correlation_id = corr_id
        start_time = time.perf_counter()

        response: Response = await call_next(request)

        duration_ms = (time.perf_counter() - start_time) * 1000.0
        metrics_store.record_request(response.status_code, duration_ms)
        response.headers["X-Correlation-ID"] = corr_id
        response.headers["X-Response-Time-Ms"] = f"{duration_ms:.2f}"
        return response

    @app.exception_handler(Exception)
    async def generic_exception_handler(request: Request, exc: Exception):
        logger.error(
            "unhandled_exception",
            path=request.url.path,
            error=str(exc),
        )
        return JSONResponse(
            status_code=500,
            content={
                "detail": "An internal server error occurred.",
                "correlationId": getattr(request.state, "correlation_id", "unknown"),
            },
        )

    app.include_router(router)
    return app


app = create_app()
