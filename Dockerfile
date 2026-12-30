FROM mcr.microsoft.com/dotnet/sdk:10.0
ENV HOME=/home/app PATH="/home/app/.jetveo/bin:${PATH}" \
    DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    JV_TEST=true JV_BLOCK_IMAP=true
WORKDIR /workspace
RUN chown app:app /workspace
USER app
RUN curl -fsSL --retry 3 https://sdk.jetveo.io/install.sh -o /tmp/install.sh \
    && JV_VERSION=0.26.0 sh /tmp/install.sh \
    && jv sdk install 0.43.0
COPY --chown=app:app app/ app/
RUN jv --project app dev demo.jvinstance --no-start
EXPOSE 62147
CMD ["jv", "--project", "app", "dev", "demo.jvinstance", "--no-build"]
