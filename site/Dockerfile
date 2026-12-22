FROM caddy:2-alpine
# Alpine's security fixes, which can be newer than the base image.
RUN apk upgrade --no-cache
# The binary carries a file capability (to bind low ports); a pod that drops all capabilities can't run it.
RUN setcap -r /usr/bin/caddy
COPY publish /srv
