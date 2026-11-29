# Builds DroverHand from source. Nothing here is published as an image (docs/adr/0009).
# Base images are pinned by digest; dependabot proposes new digests.

FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:2794448a07118a6eaf00f29ab5d2bf44928517ce5ff86505a63a69230374f599 AS build
WORKDIR /src

# Keep peak memory low on a small machine, at the cost of some build time (docs/architecture/13-deployment-and-push.md).
ENV DOTNET_NOLOGO=1 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_gcServer=0 \
    DOTNET_gcConcurrent=0 \
    MSBUILDDISABLENODEREUSE=1

# Restore is its own layer. It changes only when package versions or project files change.
COPY global.json nuget.config Directory.Build.props Directory.Packages.props ./
COPY tools/DroverHand.Analyzers/DroverHand.Analyzers.csproj tools/DroverHand.Analyzers/
COPY tools/DroverHand.Analyzers.CodeFixes/DroverHand.Analyzers.CodeFixes.csproj tools/DroverHand.Analyzers.CodeFixes/
COPY src/DroverHand.Contracts/DroverHand.Contracts.csproj src/DroverHand.Contracts/
COPY src/DroverHand.Domain/DroverHand.Domain.csproj src/DroverHand.Domain/
COPY src/DroverHand.Data/DroverHand.Data.csproj src/DroverHand.Data/
COPY src/DroverHand.Engine/DroverHand.Engine.csproj src/DroverHand.Engine/
COPY src/DroverHand.Agents/DroverHand.Agents.csproj src/DroverHand.Agents/
COPY src/DroverHand.Adapters.Anthropic/DroverHand.Adapters.Anthropic.csproj src/DroverHand.Adapters.Anthropic/
COPY src/DroverHand.Adapters.E2B/DroverHand.Adapters.E2B.csproj src/DroverHand.Adapters.E2B/
COPY src/DroverHand.Adapters.Gemini/DroverHand.Adapters.Gemini.csproj src/DroverHand.Adapters.Gemini/
COPY src/DroverHand.Adapters.DataProtection/DroverHand.Adapters.DataProtection.csproj src/DroverHand.Adapters.DataProtection/
COPY src/DroverHand.Adapters.LocalFiles/DroverHand.Adapters.LocalFiles.csproj src/DroverHand.Adapters.LocalFiles/
COPY src/DroverHand.Adapters.Mcp/DroverHand.Adapters.Mcp.csproj src/DroverHand.Adapters.Mcp/
COPY src/DroverHand.Adapters.OpenAICompatible/DroverHand.Adapters.OpenAICompatible.csproj src/DroverHand.Adapters.OpenAICompatible/
COPY src/DroverHand.Adapters.Honcho/DroverHand.Adapters.Honcho.csproj src/DroverHand.Adapters.Honcho/
COPY src/DroverHand.Adapters.SearXng/DroverHand.Adapters.SearXng.csproj src/DroverHand.Adapters.SearXng/
COPY src/DroverHand.Adapters.SystemOne/DroverHand.Adapters.SystemOne.csproj src/DroverHand.Adapters.SystemOne/
COPY src/DroverHand.Adapters.Venice/DroverHand.Adapters.Venice.csproj src/DroverHand.Adapters.Venice/
COPY src/DroverHand.Adapters.WebPush/DroverHand.Adapters.WebPush.csproj src/DroverHand.Adapters.WebPush/
COPY src/DroverHand.Client/DroverHand.Client.csproj src/DroverHand.Client/
COPY src/DroverHand.Presentation/DroverHand.Presentation.csproj src/DroverHand.Presentation/
COPY src/DroverHand.Server/DroverHand.Server.csproj src/DroverHand.Server/
RUN dotnet restore src/DroverHand.Server/DroverHand.Server.csproj

# Only the browser target of the native client is restored and built here: the image needs no phone or desktop app.
COPY src/DroverHand.Native/DroverHand.Native.csproj src/DroverHand.Native/
SHELL ["/bin/bash", "-o", "pipefail", "-c"]
# The WebAssembly linker (emcc) needs python3.
# hadolint ignore=DL3008
RUN apt-get update \
    && apt-get install -y --no-install-recommends python3 \
    && rm -rf /var/lib/apt/lists/* \
    && dotnet workload install wasm-tools \
    && dotnet restore src/DroverHand.Native/DroverHand.Native.csproj \
        -p:Configuration=Release -p:DroverHandNativeTargetFrameworks=net11.0-browserwasm

# Only the server's project graph is built: no tests, no app host.
COPY BannedSymbols.txt .editorconfig ./
COPY tools tools
COPY src src
RUN dotnet publish src/DroverHand.Server/DroverHand.Server.csproj \
    --no-restore -c Release -o /app/publish \
    -maxcpucount:1 -p:UseSharedCompilation=false -p:BuildInParallel=false

# The browser client goes in the server's web root, which the server serves at / (NativeClient:Path names another
# folder). Keep the managed linker and the WebAssembly optimizer within the container build's memory budget.
RUN DOTNET_GCHeapHardLimit=0x56000000 DOTNET_GCConserveMemory=7 EMCC_CORES=1 BINARYEN_CORES=1 \
    dotnet publish src/DroverHand.Native/DroverHand.Native.csproj \
        --no-restore -c Release -f net11.0-browserwasm -o /src/native-publish -warnaserror \
        -p:DroverHandNativeTargetFrameworks=net11.0-browserwasm -p:EmccLinkOptimizationFlag=-O1 \
        -p:UnoXamlResourcesTrimming=false \
        -maxcpucount:1 -p:UseSharedCompilation=false -p:BuildInParallel=false \
    && mkdir -p /app/publish/wwwroot \
    && cp -a /src/native-publish/wwwroot/. /app/publish/wwwroot/

FROM mcr.microsoft.com/dotnet/aspnet:11.0@sha256:ca396ece3f2a2e62c7a03f1d7d710b8bc7e8c9dea5597d091178d9f5bfca13f0 AS runtime
WORKDIR /app

# The volumes for the key ring and files are created here so they start out writable by the non-root user.
RUN mkdir -p /var/lib/droverhand/keys /var/lib/droverhand/files \
    && chown -R "$APP_UID" /var/lib/droverhand

COPY --from=build /app/publish .

ENV Files__Path=/var/lib/droverhand/files
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "DroverHand.Server.dll"]
