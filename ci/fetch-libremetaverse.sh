#!/bin/sh
# Puts the protocol stack into the Unity project.
#
# The netstandard2.1 build of LibreMetaverse references Microsoft.Extensions.Logging.Abstractions 10,
# which Unity's netstandard 2.1 profile (8.0) refuses with CS1705. The net481 build has the same API
# and loads in Unity's Mono, so that is the one the client uses.
#
# Unity's Mono ships none of the Microsoft.Extensions stack, so every assembly the protocol build
# names has to sit beside it as well (netstandard2.0 builds).
#
#   sh ci/fetch-libremetaverse.sh
set -e
DEST=client/Assets/Plugins/libremetaverse
PKG="$HOME/.nuget/packages"
mkdir -p "$DEST"
dotnet restore api/Server.csproj >/dev/null

copy_latest() {  # copy_latest <package> <tfm>
  for dll in "$PKG/$1"/*/lib/"$2"/*.dll; do [ -f "$dll" ] && cp "$dll" "$DEST/"; done
}

# the protocol itself, net481
for pkg in libremetaverse libremetaverse.assets libremetaverse.protocol libremetaverse.structureddata \
           libremetaverse.transport libremetaverse.types libremetaverse.imaging.abstractions; do
  for dll in "$PKG/$pkg"/*/lib/net481/*.dll; do [ -f "$dll" ] && cp "$dll" "$DEST/"; done
done

# everything it depends on (8.x netstandard2.0 builds — 10.x breaks IL2CPP)
for pkg in microsoft.extensions.logging.abstractions microsoft.extensions.dependencyinjection.abstractions \
           microsoft.extensions.dependencyinjection microsoft.extensions.objectpool microsoft.extensions.logging \
           microsoft.extensions.options microsoft.extensions.primitives microsoft.extensions.configuration \
           microsoft.extensions.configuration.abstractions microsoft.extensions.configuration.binder \
           microsoft.extensions.logging.configuration microsoft.extensions.options.configurationextensions \
           microsoft.extensions.logging.console microsoft.bcl.asyncinterfaces microsoft.bcl.timeprovider \
           microsoft.net.stringtools system.text.json system.text.encodings.web system.threading.channels \
           system.threading.ratelimiting system.collections.immutable system.memory system.buffers \
           system.numerics.vectors system.io.hashing system.threading.tasks.extensions \
           system.runtime.compilerservices.unsafe system.diagnostics.diagnosticsource \
           system.io.pipelines system.componentmodel.annotations messagepack messagepack.annotations \
           utf8stringinterpolation zlogger corej2k zlibcore pfim oggvorbisencoder; do
  copy_latest "$pkg" netstandard2.0
done

# Do not ship Microsoft.Bcl.HashCode — Unity's netstandard 2.1 already defines System.HashCode (CS0433).
rm -f "$DEST/Microsoft.Bcl.HashCode.dll"

# Build the Android-safe WinHttpHandler stub (real HttpMessageHandler subclass for IL2CPP).
dotnet build client/tools/stub.csproj -c Release -o /tmp/splat-winhttp-stub \
  /p:AssemblyName=System.Net.Http.WinHttpHandler /p:SrcFile=WinHttpStub.cs >/dev/null
cp /tmp/splat-winhttp-stub/System.Net.Http.WinHttpHandler.dll "$DEST/System.Net.Http.WinHttpHandler.dll"
rm -rf client/tools/obj client/tools/bin /tmp/splat-winhttp-stub

echo "protocol stack copied to $DEST"
