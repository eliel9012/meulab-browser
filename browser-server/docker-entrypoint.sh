#!/bin/sh
# Starts the virtual display, then replaces this shell with the server so that
# signals from tini reach Node directly and it can close Chromium cleanly.
set -eu

# Other commands, such as "node src/pair.js", need no display.
if [ "$*" = "node src/server.js" ]; then
  mkdir -p "$HOME"
  n="${DISPLAY#:}"
  rm -f "/tmp/.X${n}-lock" "/tmp/.X11-unix/X${n}"
  Xvfb "$DISPLAY" -screen 0 1280x1400x24 -nolisten tcp &
  i=0
  while [ ! -S "/tmp/.X11-unix/X${n}" ]; do
    i=$((i + 1))
    if [ "$i" -gt 100 ]; then echo 'Xvfb did not start' >&2; exit 1; fi
    sleep 0.1
  done
fi

exec "$@"
