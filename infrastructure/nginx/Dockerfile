FROM nginx:alpine

# Install inotify so the container can detect upstream file changes.
RUN apk add --no-cache inotify-tools

RUN mkdir -p /etc/nginx/dynamic

COPY watch-upstream.sh /usr/local/bin/watch-upstream.sh

RUN chmod +x /usr/local/bin/watch-upstream.sh

CMD ["/bin/sh", "-c", "/usr/local/bin/watch-upstream.sh & exec nginx -g 'daemon off;'"]
