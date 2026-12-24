# The beta image: the exact image staging built and tested, plus these two settings: the server is beta, and how its
# updates come in (Container Manager offers Update only for the tag latest). They are the one deliberate difference from
# what production ships ("ship it" puts the number, the minor and latest on the image without them). The first stays an
# override for the dev and QA stacks (docs/development.md#release-flow).
ARG BASE
FROM ${BASE}
ENV REQUESTARR_ENVIRONMENT=staging
COPY <<EOF /app/package_info
UpdateMethod=Docker
UpdateMethodMessage=Updates come from the container: in Portainer, Recreate it with Re-pull image on. In Container Manager, download the beta tag again, then Reset it.
EOF
