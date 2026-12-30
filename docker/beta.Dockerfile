# The beta image: the exact image staging built and tested, plus one setting: the server is beta. It's the one deliberate
# difference from what production ships ("ship it" puts the number, the minor and latest on the image without it), and
# stays an override for the dev and QA stacks (docs/development.md#release-flow).
ARG BASE
FROM ${BASE}
ENV REQUESTARR_ENVIRONMENT=staging
