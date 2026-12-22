FROM caddy:2-alpine
# The binary carries a file capability (to bind low ports); a pod that drops all capabilities can't run it.
RUN setcap -r /usr/bin/caddy
COPY publish /srv
