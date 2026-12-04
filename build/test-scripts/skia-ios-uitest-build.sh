#!/bin/bash
set -euo pipefail
IFS=$'\n\t'

_TFM="${TFM:=net10.0-ios}"

_NATIVEAOT="${UNO_IOS_NATIVEAOT:=false}"

cd $BUILD_SOURCESDIRECTORY/src/SamplesApp/SamplesApp

# bash 3.2 (macOS) treats an empty array as unset under set -u, hence the ${..+..} expansion below.
_EXTRA_ARGS=()
_BINLOG_NAME=skia-ios-netcoremobile-sampleapp
if [ "$_NATIVEAOT" == "true" ]; then
	# A simulator app can't be published, so the build is told it is publishing: NativeAOT only runs then.
	_EXTRA_ARGS+=(-p:SkiaPublishAot=true -p:_IsPublishing=true)
	_BINLOG_NAME=skia-ios-nativeaot-sampleapp
fi

dotnet build -f "$_TFM" -c Release "-p:UnoTargetFrameworkOverride=$_TFM" -p:UNO_DISABLE_ANALYZERS_IN_SAMPLES=true ${_EXTRA_ARGS[@]+"${_EXTRA_ARGS[@]}"} /bl:$BUILD_ARTIFACTSTAGINGDIRECTORY/$_BINLOG_NAME.binlog
