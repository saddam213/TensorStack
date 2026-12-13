dotnet build TensorStack.Common/TensorStack.Common.csproj -c Release
dotnet pack TensorStack.Common/TensorStack.Common.csproj -c Release

dotnet build TensorStack.Media/TensorStack.Media.csproj -c Release
dotnet pack TensorStack.Media/TensorStack.Media.csproj -c Release

dotnet build TensorStack.StableDiffusionCpp/TensorStack.StableDiffusionCpp.csproj -c Release
dotnet pack TensorStack.StableDiffusionCpp/TensorStack.StableDiffusionCpp.csproj -c Release

dotnet build TensorStack.LLM/TensorStack.LLM.csproj -c Release
dotnet pack TensorStack.LLM/TensorStack.LLM.csproj -c Release

dotnet build TensorStack.AudioCpp/TensorStack.AudioCpp.csproj -c Release
dotnet pack TensorStack.AudioCpp/TensorStack.AudioCpp.csproj -c Release

dotnet build TensorStack.LlamaCpp/TensorStack.LlamaCpp.csproj -c Release
dotnet pack TensorStack.LlamaCpp/TensorStack.LlamaCpp.csproj -c Release

dotnet build TensorStack.FastFlowLM/TensorStack.FastFlowLM.csproj -c Release
dotnet pack TensorStack.FastFlowLM/TensorStack.FastFlowLM.csproj -c Release

dotnet build TensorStack.VisionCpp/TensorStack.VisionCpp.csproj -c Release
dotnet pack TensorStack.VisionCpp/TensorStack.VisionCpp.csproj -c Release

dotnet build TensorStack.WPF/TensorStack.WPF.csproj -c Release
dotnet pack TensorStack.WPF/TensorStack.WPF.csproj -c Release