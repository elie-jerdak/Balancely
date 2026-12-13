#!/bin/sh

WATCH_DIR="/etc/nginx/dynamic"
TARGET_FILE="upstreams.conf"

echo "Nginx upstream watcher started."

inotifywait -m \
    -e close_write,moved_to,create \
    --format '%f' \
    "$WATCH_DIR" |
while IFS= read -r changed_file; do

    if [ "$changed_file" != "$TARGET_FILE" ]; then
        continue
    fi

    echo "Detected upstream configuration change."

    if nginx -t; then
        echo "Nginx configuration is valid."

        if nginx -s reload; then
            echo "Nginx gracefully reloaded."
        else
            echo "ERROR: Nginx reload failed."
        fi
    else
        echo "ERROR: Invalid Nginx configuration. Keeping current configuration."
    fi

done
