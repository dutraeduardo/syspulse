# syntax=docker/dockerfile:1

FROM rust:1.85-alpine AS build
RUN apk add --no-cache musl-dev
WORKDIR /src
COPY syspulse-agent/Cargo.toml ./Cargo.toml
COPY syspulse-agent/src ./src
RUN cargo build --release --locked 2>/dev/null || cargo build --release

FROM alpine:3.21 AS runtime
RUN addgroup -S syspulse && adduser -S -G syspulse syspulse
COPY --from=build /src/target/release/syspulse-agent /usr/local/bin/syspulse-agent
USER syspulse
ENTRYPOINT ["/usr/local/bin/syspulse-agent"]
CMD ["--endpoint", "http://api:5190/api/v1/ingest", "--interval-ms", "1000"]
