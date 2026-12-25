import assert from "node:assert/strict";
import { describe, it } from "node:test";
import { buildChartGeometry, computeBounds } from "../chart";
import {
  formatBytes,
  formatCelsius,
  formatClockTime,
  formatPercent,
  formatRate,
  formatUptime,
} from "../format";
import { parseSseChunk } from "../sse";

describe("formatters", () => {
  it("formats bytes, rates, percentages, uptime, and temperature deterministically", () => {
    assert.equal(formatBytes(0), "0 B");
    assert.equal(formatBytes(1024), "1.0 KiB");
    assert.equal(formatBytes(5 * 1024 * 1024 * 1024), "5.0 GiB");
    assert.equal(formatRate(0), "0 B/s");
    assert.equal(formatRate(2048), "2.00 KB/s");
    assert.equal(formatRate(12.5 * 1024 * 1024), "12.5 MB/s");
    assert.equal(formatPercent(42.34), "42.3%");
    assert.equal(formatPercent(140), "100.0%");
    assert.equal(formatPercent(Number.NaN), "0.0%");
    assert.equal(formatUptime(90061), "1d 1h 1m");
    assert.equal(formatCelsius(55.75), "55.8 °C");
    assert.equal(formatClockTime("not-a-timestamp"), "--:--:--");
  });
});

describe("chart geometry", () => {
  it("handles empty, single-point, flat, and multi-point series without NaN", () => {
    const empty = buildChartGeometry([], 200, 80, 0, 100);
    assert.equal(empty.linePath, "");
    assert.equal(empty.areaPath, "");

    const single = buildChartGeometry([50], 200, 80, 0, 100);
    assert.ok(single.linePath.startsWith("M0.0,"));
    assert.ok(!single.linePath.includes("NaN"));

    const flatBounds = computeBounds([12, 12, 12]);
    assert.ok(flatBounds.max > flatBounds.min);

    const multi = buildChartGeometry([10, 40, 25, 80], 200, 80, 0, 100);
    assert.ok(multi.linePath.includes("L200.0,"));
    assert.ok(multi.areaPath.endsWith("Z"));
    assert.ok(!multi.areaPath.includes("NaN"));
  });
});

describe("SSE parser", () => {
  it("splits complete frames, skips ping comments, and retains partial remainders", () => {
    const raw =
      ": connected\n\n" +
      ": ping\n\n" +
      'event: telemetry\ndata: {"cpu":12}\n\n' +
      'event: alert\ndata: {"status":"Firing"}\n\n' +
      "event: telemetry\ndata: {\"partial\":";

    const parsed = parseSseChunk(raw);
    assert.equal(parsed.frames.length, 2);
    assert.deepEqual(parsed.frames[0], {
      event: "telemetry",
      data: '{"cpu":12}',
    });
    assert.deepEqual(parsed.frames[1], {
      event: "alert",
      data: '{"status":"Firing"}',
    });
    assert.equal(parsed.remainder, 'event: telemetry\ndata: {"partial":');
  });

  it("handles CRLF delimiters and multi-line data blocks", () => {
    const crlf = "event: alert\r\ndata: line1\r\ndata: line2\r\n\r\n";
    const parsed = parseSseChunk(crlf);
    assert.equal(parsed.frames.length, 1);
    assert.deepEqual(parsed.frames[0], {
      event: "alert",
      data: "line1\nline2",
    });
    assert.equal(parsed.remainder, "");
  });
});
