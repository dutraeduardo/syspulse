# syntax=docker/dockerfile:1

FROM node:22-alpine AS deps
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci

FROM node:22-alpine AS build
WORKDIR /app
COPY --from=deps /app/node_modules ./node_modules
COPY . .
ARG NEXT_PUBLIC_API_BASE_URL=http://127.0.0.1:5190
ENV NEXT_PUBLIC_API_BASE_URL=${NEXT_PUBLIC_API_BASE_URL}
RUN npm run build

FROM node:22-alpine AS runtime
RUN addgroup -S syspulse && adduser -S -G syspulse syspulse
WORKDIR /app
ENV NODE_ENV=production \
    PORT=3190 \
    HOSTNAME=0.0.0.0
COPY --from=build --chown=syspulse:syspulse /app/.next/standalone ./
COPY --from=build --chown=syspulse:syspulse /app/.next/static ./.next/static
EXPOSE 3190
USER syspulse
CMD ["node", "server.js"]
