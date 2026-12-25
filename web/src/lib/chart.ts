/**
 * Pure SVG chart geometry helpers for zero-dependency time-series rendering.
 */

/** Computed vertical axis bounds for an SVG time-series chart. */
export interface SvgBounds {
  min: number;
  max: number;
}

/** Precomputed SVG path strings and axis bounds for rendering a metric series. */
export interface ChartGeometry {
  linePath: string;
  areaPath: string;
  min: number;
  max: number;
}

/** Computes safe Y-axis bounds honoring optional fixed min/max values. */
export function computeBounds(
  values: readonly number[],
  fixedMin?: number,
  fixedMax?: number,
): SvgBounds {
  const finite = values.filter((v) => Number.isFinite(v));
  const rawMin = finite.length > 0 ? Math.min(...finite) : 0;
  const rawMax = finite.length > 0 ? Math.max(...finite) : 1;

  const min = fixedMin !== undefined ? fixedMin : Math.min(0, rawMin);
  let max = fixedMax !== undefined ? fixedMax : rawMax;

  if (max <= min) {
    max = min + 1;
  } else if (fixedMax === undefined) {
    // Provide modest headroom so peaks do not hug the top edge.
    max = min + (max - min) * 1.12;
  }

  return { min, max };
}

/** Builds SVG polyline and filled-area paths for a numeric series without emitting NaN. */
export function buildChartGeometry(
  values: readonly number[],
  width: number,
  height: number,
  fixedMin?: number,
  fixedMax?: number,
): ChartGeometry {
  const w = Math.max(1, width);
  const h = Math.max(1, height);
  const { min, max } = computeBounds(values, fixedMin, fixedMax);
  const span = Math.max(1e-6, max - min);

  if (values.length === 0) {
    return { linePath: "", areaPath: "", min, max };
  }

  const sanitized = values.map((v) => (Number.isFinite(v) ? v : min));
  const points: Array<[number, number]> =
    sanitized.length === 1
      ? [
          [0, yFor(sanitized[0], min, span, h)],
          [w, yFor(sanitized[0], min, span, h)],
        ]
      : sanitized.map((val, idx) => {
          const x = (idx / (sanitized.length - 1)) * w;
          const y = yFor(val, min, span, h);
          return [x, y];
        });

  const linePath = points
    .map(([x, y], idx) => `${idx === 0 ? "M" : "L"}${x.toFixed(1)},${y.toFixed(1)}`)
    .join(" ");

  const firstX = points[0][0].toFixed(1);
  const lastX = points[points.length - 1][0].toFixed(1);
  const bottom = h.toFixed(1);
  const areaPath = `${linePath} L${lastX},${bottom} L${firstX},${bottom} Z`;

  return { linePath, areaPath, min, max };
}

function yFor(value: number, min: number, span: number, height: number): number {
  const ratio = Math.max(0, Math.min(1, (value - min) / span));
  return height - ratio * (height - 4) - 2;
}
