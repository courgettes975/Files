// C interface of NexusBridge.dylib (the .NET NativeAOT bridge to the Nexus.* modules).
#pragma once
#include <stdint.h>

typedef void (*nexus_callback)(int64_t token, const char *json, int32_t final);

void nexus_set_callback(nexus_callback callback);
char *nexus_call(const char *method, const char *json);
int64_t nexus_start(const char *method, const char *json);
void nexus_cancel(int64_t token);
void nexus_free(char *pointer);
