/**
 * Incremental Server-Sent Events (SSE) frame parser supporting partial chunks and comments.
 */

/** Parsed Server-Sent Events frame containing event name and payload text. */
export interface SseFrame {
  event: string;
  data: string;
}

/** Result of parsing an incremental SSE chunk with any trailing incomplete buffer. */
export interface SseParseResult {
  frames: SseFrame[];
  remainder: string;
}

/**
 * Parses complete SSE blocks separated by blank lines while preserving any trailing incomplete chunk.
 * Comment lines starting with `:` (such as `: ping` heartbeats) are skipped cleanly.
 */
export function parseSseChunk(buffer: string): SseParseResult {
  const normalized = buffer.replace(/\r\n/g, "\n");
  const blocks = normalized.split("\n\n");
  const remainder = blocks.pop() ?? "";
  const frames: SseFrame[] = [];

  for (const block of blocks) {
    if (!block.trim()) {
      continue;
    }

    let event = "message";
    const dataLines: string[] = [];

    for (const line of block.split("\n")) {
      if (line.startsWith(":")) {
        continue;
      }
      if (line.startsWith("event:")) {
        event = line.slice(6).trim() || "message";
      } else if (line.startsWith("data:")) {
        const value = line.slice(5);
        dataLines.push(value.startsWith(" ") ? value.slice(1) : value);
      }
    }

    if (dataLines.length > 0) {
      frames.push({ event, data: dataLines.join("\n") });
    }
  }

  return { frames, remainder };
}
