"""Server-owned shared environment: time of day, its speed and weather.

PC and mobile clients show the same COZY sky/clock/weather by following this state, and
the time-of-day crowd prior follows the same clock. It is a presentation and prior clock
only: the simulation run clock, sensor ages and command expiry never jump with it.
Weather is a synthetic scenario setting, not an observation.
"""

from __future__ import annotations

from math import floor, isfinite
from time import monotonic
from typing import Literal

from pydantic import BaseModel, ConfigDict, Field

DAY_S = 86400.0
SCALES = (1.0, 20.0, 60.0)
WEATHER_ROADS = {"clear": "dry", "fog": "dry", "rain": "wet", "snow": "snow"}


class EnvironmentUpdate(BaseModel):
    model_config = ConfigDict(extra="forbid")
    time_of_day: str | None = Field(default=None, pattern=r"^\d{2}:\d{2}(:\d{2})?$")
    scale: Literal[1, 20, 60] | None = None
    weather: Literal["clear", "fog", "rain", "snow"] | None = None
    road_condition: Literal["dry", "wet", "snow"] | None = None


def clock_seconds(value: str) -> float:
    parts = [int(part) for part in value.split(":")]
    hours, minutes, seconds = (parts + [0])[:3]
    if not (0 <= hours < 24 and 0 <= minutes < 60 and 0 <= seconds < 60):
        raise ValueError("time of day out of range")
    return float(hours * 3600 + minutes * 60 + seconds)


def format_clock(seconds: float) -> str:
    whole = floor(seconds) % 86400
    return f"{whole // 3600:02d}:{whole // 60 % 60:02d}:{whole % 60:02d}"


class EnvironmentClock:
    def __init__(self, start_s: float, wall_clock=monotonic):
        self.wall_clock = wall_clock
        self.start_s = float(start_s) % DAY_S
        self.anchor_wall = wall_clock()
        self.anchor_tod = self.start_s
        self.scale = 1.0
        self.weather = "clear"
        self.road_condition = WEATHER_ROADS["clear"]
        self.time_overridden = False
        self.revision = 0

    def time_of_day_s(self) -> float:
        elapsed = max(0.0, self.wall_clock() - self.anchor_wall)
        return (self.anchor_tod + elapsed * self.scale) % DAY_S

    def set_time(self, time_of_day: str | float, overridden: bool = True) -> None:
        tod = clock_seconds(time_of_day) if isinstance(time_of_day, str) else float(time_of_day)
        if not isfinite(tod) or not 0 <= tod < DAY_S:
            raise ValueError("time of day out of range")
        self.anchor_wall, self.anchor_tod = self.wall_clock(), tod
        self.time_overridden = overridden
        self.revision += 1

    def reset_time(self) -> None:
        self.set_time(self.start_s, overridden=False)

    def set_scale(self, scale: float) -> None:
        if float(scale) not in SCALES:
            raise ValueError("unsupported time scale")
        # Re-anchor so the shown time does not jump when the rate changes.
        self.anchor_tod, self.anchor_wall = self.time_of_day_s(), self.wall_clock()
        self.scale = float(scale)
        self.revision += 1

    def set_weather(self, weather: str, road_condition: str | None = None) -> None:
        if weather not in WEATHER_ROADS:
            raise ValueError("unsupported weather")
        self.weather = weather
        self.road_condition = road_condition or WEATHER_ROADS[weather]
        self.revision += 1

    def apply(self, update: EnvironmentUpdate) -> None:
        if update.road_condition is not None and update.weather is None:
            raise ValueError("road_condition requires weather")
        if update.scale is not None:
            self.set_scale(update.scale)
        if update.time_of_day is not None:
            self.set_time(update.time_of_day)
        if update.weather is not None:
            self.set_weather(update.weather, update.road_condition)

    def snapshot(self) -> dict:
        tod = self.time_of_day_s()
        return {
            "schema_version": 1,
            "authority": "server",
            "time_of_day": format_clock(tod),
            "time_of_day_s": round(tod, 3),
            "scale": self.scale,
            "time_override": self.time_overridden,
            "weather": self.weather,
            "road_condition": self.road_condition,
            "revision": self.revision,
            "note": "display/crowd-prior clock only; not the simulation run clock",
        }
