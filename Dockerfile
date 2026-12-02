FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY src/LinkBalaa.Web/LinkBalaa.Web.csproj src/LinkBalaa.Web/
RUN dotnet restore src/LinkBalaa.Web/LinkBalaa.Web.csproj

COPY src/ src/
RUN dotnet publish src/LinkBalaa.Web/LinkBalaa.Web.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

COPY --from=build /app ./

RUN mkdir -p /app/data && chown -R app:app /app
USER app

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
VOLUME ["/app/data"]

ENTRYPOINT ["dotnet", "LinkBalaa.Web.dll"]
