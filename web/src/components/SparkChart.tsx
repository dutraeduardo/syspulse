"use client";

import React, { useMemo } from "react";
import { buildChartGeometry } from "@/lib/chart";

/** Props for the dual/single lightweight SVG time-series chart. */
export interface SparkChartProps {
  primaryValues: readonly number[];
  primaryColor: string;
  primaryLabel?: string;
  secondaryValues?: readonly number[];
  secondaryColor?: string;
  secondaryLabel?: string;
  height?: number;
  fixedMin?: number;
  fixedMax?: number;
  formatTick?: (value: number) => string;
  testId?: string;
}

/**
 * Zero-dependency responsive SVG time-series chart with crisp gridlines and subtle area fill.
 */
export function SparkChart({
  primaryValues,
  primaryColor,
  secondaryValues,
  secondaryColor = "#38BDF8",
  height = 148,
  fixedMin,
  fixedMax,
  formatTick,
}: SparkChartProps): React.JSX.Element {
  const viewWidth = 600;
  const viewHeight = 140;

  const { primary, secondary, sharedMax } = useMemo(() => {
    const combined =
      secondaryValues && secondaryValues.length > 0
        ? [...primaryValues, ...secondaryValues]
        : primaryValues;
    const base = buildChartGeometry(
      combined,
      viewWidth,
      viewHeight,
      fixedMin,
      fixedMax,
    );
    const prim = buildChartGeometry(
      primaryValues,
      viewWidth,
      viewHeight,
      base.min,
      base.max,
    );
    const sec =
      secondaryValues && secondaryValues.length > 0
        ? buildChartGeometry(
            secondaryValues,
            viewWidth,
            viewHeight,
            base.min,
            base.max,
          )
        : null;
    return { primary: prim, secondary: sec, sharedMax: base.max };
  }, [primaryValues, secondaryValues, fixedMin, fixedMax]);

  const maxLabel = formatTick ? formatTick(sharedMax) : sharedMax.toFixed(0);
  const midLabel = formatTick
    ? formatTick((sharedMax + (fixedMin ?? 0)) / 2)
    : ((sharedMax + (fixedMin ?? 0)) / 2).toFixed(0);

  return (
    <div className="flex w-full items-stretch gap-2.5" style={{ height }}>
      <div className="flex w-14 shrink-0 flex-col justify-between py-0.5 text-right text-[10px] font-mono-tech tabular text-[#71717A]">
        <span>{maxLabel}</span>
        <span>{midLabel}</span>
        <span>{formatTick ? formatTick(fixedMin ?? 0) : (fixedMin ?? 0)}</span>
      </div>
      <div className="relative min-w-0 flex-1">
        <svg
          viewBox={`0 0 ${viewWidth} ${viewHeight}`}
          preserveAspectRatio="none"
          className="h-full w-full overflow-visible"
          role="img"
          aria-label="Time series chart"
        >
          <line
            x1={0}
            y1={0}
            x2={viewWidth}
            y2={0}
            stroke="#1C1C22"
            strokeWidth="1"
            vectorEffect="non-scaling-stroke"
          />
          <line
            x1={0}
            y1={viewHeight * 0.25}
            x2={viewWidth}
            y2={viewHeight * 0.25}
            stroke="#19191F"
            strokeWidth="1"
            vectorEffect="non-scaling-stroke"
          />
          <line
            x1={0}
            y1={viewHeight * 0.5}
            x2={viewWidth}
            y2={viewHeight * 0.5}
            stroke="#202028"
            strokeWidth="1"
            strokeDasharray="3 4"
            vectorEffect="non-scaling-stroke"
          />
          <line
            x1={0}
            y1={viewHeight * 0.75}
            x2={viewWidth}
            y2={viewHeight * 0.75}
            stroke="#19191F"
            strokeWidth="1"
            vectorEffect="non-scaling-stroke"
          />
          <line
            x1={0}
            y1={viewHeight}
            x2={viewWidth}
            y2={viewHeight}
            stroke="#22222A"
            strokeWidth="1"
            vectorEffect="non-scaling-stroke"
          />

          {primary.areaPath && (
            <path d={primary.areaPath} fill={primaryColor} fillOpacity={0.11} />
          )}
          {secondary?.areaPath && (
            <path d={secondary.areaPath} fill={secondaryColor} fillOpacity={0.09} />
          )}
          {secondary?.linePath && (
            <path
              d={secondary.linePath}
              fill="none"
              stroke={secondaryColor}
              strokeWidth="1.5"
              vectorEffect="non-scaling-stroke"
              strokeLinejoin="round"
              strokeLinecap="round"
            />
          )}
          {primary.linePath && (
            <path
              d={primary.linePath}
              fill="none"
              stroke={primaryColor}
              strokeWidth="1.75"
              vectorEffect="non-scaling-stroke"
              strokeLinejoin="round"
              strokeLinecap="round"
            />
          )}
        </svg>
        {primaryValues.length === 0 && (
          <div className="pointer-events-none absolute inset-0 flex items-center justify-center text-xs text-[#71717A]">
            Awaiting live telemetry samples...
          </div>
        )}
      </div>
    </div>
  );
}
