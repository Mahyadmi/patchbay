# Builds Patchbay as a public demo. For normal use, see the README instead.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /app
COPY src/Patchbay/ .
RUN dotnet publish -c Release -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
RUN apt-get update && apt-get install -y --no-install-recommends libsqlite3-0 tzdata && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /out .
RUN mkdir /storage && chown $APP_UID /storage
USER $APP_UID
ENV TZ=Europe/London PublicDemo=true BehindProxy=true OpenBrowser=false DataPath=/storage DOTNET_gcServer=0
# The hosting company chooses the port and passes it as PORT.
CMD ["sh", "-c", "exec dotnet Patchbay.dll --Urls http://0.0.0.0:${PORT:-8080}"]
