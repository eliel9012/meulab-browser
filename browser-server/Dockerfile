# Remote rendering server: distribution Chromium, run headful on a virtual X display.
# Builds for amd64 and arm64.
FROM node:22.20.0-bookworm-slim

# chromium follows Debian's security updates: rebuild with --pull --no-cache to get them.
RUN apt-get update \
 && apt-get install -y --no-install-recommends \
      chromium xvfb xauth openssl ca-certificates tini \
      fonts-dejavu-core fonts-liberation fonts-noto-color-emoji \
 && rm -rf /var/lib/apt/lists/* \
 && groupadd --gid 10001 app \
 && useradd --uid 10001 --gid app --no-create-home --home-dir /tmp/home app \
 && install -d -o app -g app -m 700 /data

WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci --omit=dev && npm cache clean --force
COPY src ./src
COPY --chmod=755 docker-entrypoint.sh /usr/local/bin/docker-entrypoint.sh

# /usr/bin/chromium is a shell wrapper; this is the program itself.
# NO_SANDBOX is deliberately not set: see docs/SERVIDOR.md.
ENV NODE_ENV=production \
    CHROMIUM=/usr/lib/chromium/chromium \
    DATA_DIR=/data \
    PORT=8640 \
    DISPLAY=:99 \
    HOME=/tmp/home

USER app
EXPOSE 8640

# /health needs a token, so a 401 over TLS is the proof that the server is answering.
# It does not prove that Chromium can start.
HEALTHCHECK --interval=30s --timeout=10s --start-period=20s --retries=3 \
  CMD node -e "require('https').get({host:'127.0.0.1',port:process.env.PORT,path:'/health',rejectUnauthorized:false},r=>process.exit(r.statusCode===401?0:1)).on('error',()=>process.exit(1))"

ENTRYPOINT ["/usr/bin/tini", "--", "/usr/local/bin/docker-entrypoint.sh"]
CMD ["node", "src/server.js"]
