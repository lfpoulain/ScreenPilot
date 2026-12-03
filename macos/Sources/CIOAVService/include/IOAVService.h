#ifndef SCREENPILOT_IOAVSERVICE_H
#define SCREENPILOT_IOAVSERVICE_H

#include <CoreFoundation/CoreFoundation.h>
#include <IOKit/IOKitLib.h>

// API privée d'IOKit (non documentée) : accès I2C/DDC aux écrans externes des Mac Apple Silicon.
// Mêmes déclarations que MonitorControl, Lunar et m1ddc.

typedef CFTypeRef IOAVServiceRef;

/// Service AV d'un DCPAVServiceProxy ; NULL si indisponible. À libérer avec CFRelease.
extern IOAVServiceRef _Nullable IOAVServiceCreateWithService(CFAllocatorRef _Nullable allocator, io_service_t service)
    CF_RETURNS_RETAINED;

extern IOReturn IOAVServiceReadI2C(IOAVServiceRef _Nonnull service, uint32_t chipAddress, uint32_t offset,
                                   void * _Nonnull outputBuffer, uint32_t outputBufferSize);

extern IOReturn IOAVServiceWriteI2C(IOAVServiceRef _Nonnull service, uint32_t chipAddress, uint32_t dataAddress,
                                    void * _Nonnull inputBuffer, uint32_t inputBufferSize);

#endif
