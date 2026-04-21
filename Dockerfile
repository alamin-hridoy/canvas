FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY task6.csproj ./
RUN dotnet restore task6.csproj

COPY . ./
RUN dotnet publish task6.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app

ENV ASPNETCORE_ENVIRONMENT=Production
ENV PORT=10000

COPY --from=build /app/publish ./

EXPOSE 10000

ENTRYPOINT ["dotnet", "task6.dll"]
