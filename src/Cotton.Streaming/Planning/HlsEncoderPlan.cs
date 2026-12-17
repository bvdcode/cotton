// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Cotton.Streaming
{
    internal record HlsEncoderPlan(int? MaximumWidth, int? MaximumHeight, int Quantizer, int AudioBitRate);
}
