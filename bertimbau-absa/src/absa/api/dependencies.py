"""Dependency injection and state management for FastAPI."""

from __future__ import annotations

import os
from collections import Counter, deque
from pathlib import Path
from typing import Optional

import numpy as np
from fastapi import HTTPException, status

from ..config import APIConfig, load_api_config
from ..inference import ABSAPipeline
from ..logging_config import get_logger
from ..taxonomy import get_taxonomy

logger = get_logger(__name__)

_pipeline_instance: Optional[ABSAPipeline] = None
_api_config: Optional[APIConfig] = None


class OperationalMetrics:
    """In-memory operational telemetry for Prometheus /metrics scraping."""

    def __init__(self) -> None:
        self.requests_total: int = 0
        self.errors_total: int = 0
        self.reviews_analyzed_total: int = 0
        self.no_aspect_reviews_total: int = 0
        self.aspect_counts: Counter = Counter()
        self.sentiment_counts: Counter = Counter()
        self.latencies_ms: deque[float] = deque(maxlen=1000)

    def record_request(self, status_code: int, duration_ms: float) -> None:
        self.requests_total += 1
        if status_code >= 400:
            self.errors_total += 1
        self.latencies_ms.append(duration_ms)

    def record_analysis(self, aspects: list) -> None:
        self.reviews_analyzed_total += 1
        if not aspects:
            self.no_aspect_reviews_total += 1
            return
        for item in aspects:
            aspect = item.aspect if hasattr(item, "aspect") else item.get("aspect")
            sentiment = item.sentiment if hasattr(item, "sentiment") else item.get("sentiment")
            if aspect:
                self.aspect_counts[aspect] += 1
            if sentiment:
                self.sentiment_counts[sentiment] += 1

    def render_prometheus(self) -> str:
        arr = np.array(self.latencies_ms) if self.latencies_ms else np.array([0.0])
        p50 = float(np.percentile(arr, 50))
        p95 = float(np.percentile(arr, 95))
        p99 = float(np.percentile(arr, 99))
        no_aspect_ratio = (
            self.no_aspect_reviews_total / self.reviews_analyzed_total
            if self.reviews_analyzed_total > 0
            else 0.0
        )

        lines = [
            f"absa_http_requests_total {self.requests_total}",
            f"absa_http_errors_total {self.errors_total}",
            f"absa_reviews_analyzed_total {self.reviews_analyzed_total}",
            f"absa_no_aspect_ratio {no_aspect_ratio:.4f}",
            f"absa_latency_ms_p50 {p50:.2f}",
            f"absa_latency_ms_p95 {p95:.2f}",
            f"absa_latency_ms_p99 {p99:.2f}",
            f"absa_aspect_model_loaded {1 if is_aspect_model_loaded() else 0}",
            f"absa_sentiment_model_loaded {1 if is_sentiment_model_loaded() else 0}",
        ]
        for aspect, count in sorted(self.aspect_counts.items()):
            lines.append(f'absa_predicted_aspects_total{{aspect="{aspect}"}} {count}')
        for sentiment, count in sorted(self.sentiment_counts.items()):
            lines.append(f'absa_predicted_sentiments_total{{sentiment="{sentiment}"}} {count}')
        return "\n".join(lines) + "\n"


metrics_store = OperationalMetrics()


def get_api_config() -> APIConfig:
    """Get loaded API configuration."""
    global _api_config
    if _api_config is None:
        cfg_path = Path(__file__).parent.parent.parent.parent / "configs" / "api.yaml"
        _api_config = load_api_config(cfg_path if cfg_path.exists() else None)
    return _api_config


def set_pipeline(pipeline: Optional[ABSAPipeline]) -> None:
    """Set active pipeline instance."""
    global _pipeline_instance
    _pipeline_instance = pipeline


def reload_models_from_disk() -> bool:
    """Attempt to reload exported artifacts from disk without restarting."""
    config = get_api_config()
    taxonomy = get_taxonomy()
    aspect_path = Path(config.aspect_detector_path)
    sentiment_path = Path(config.sentiment_classifier_path)

    if not (aspect_path.exists() and sentiment_path.exists()):
        set_pipeline(None)
        return False

    try:
        pipeline = ABSAPipeline.from_artifacts(
            aspect_detector_dir=aspect_path,
            sentiment_classifier_dir=sentiment_path,
            taxonomy=taxonomy,
        )
        set_pipeline(pipeline)
        logger.info("models_reloaded_successfully")
        return True
    except Exception as exc:
        logger.error("models_reload_failed", error=str(exc))
        set_pipeline(None)
        return False


def get_admin_api_key() -> str:
    return os.environ.get("ABSA_ADMIN_API_KEY", "yourfood-internal-admin-key")


def get_pipeline() -> ABSAPipeline:
    """Dependency that returns the loaded ABSAPipeline or raises 503."""
    global _pipeline_instance
    if _pipeline_instance is None:
        raise HTTPException(
            status_code=status.HTTP_503_SERVICE_UNAVAILABLE,
            detail="ABSA models are not currently loaded or available.",
        )
    return _pipeline_instance


def is_aspect_model_loaded() -> bool:
    return _pipeline_instance is not None and _pipeline_instance.aspect_detector is not None


def is_sentiment_model_loaded() -> bool:
    return _pipeline_instance is not None and _pipeline_instance.sentiment_classifier is not None
