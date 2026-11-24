# tools 目录里不能编译的项目（2026-11-25）

受跟踪的 tools 项目共 53 个，下面 43 个的源码仍写着 `using OcctSharp`（旧包已不再引用），或引用了不存在的文件。
这是静态检查：没有逐个编译，没列出的项目也不保证能编译；同一目录下几个项目共用源码时各列一行。它们都不在 `Cadoryx.slnx` 里，不影响应用和测试。
**修还是删由用户决定**；没有删除任何一个。其中 `StorageBench` 是唯一不依赖窗口的性能工具，R8 会用到，建议修；
`GeneralSurfaceKernelCandidate/drafts` 是 R10 可行性研究的参考，建议留到那时。

| 项目 | using OcctSharp 的文件 | 缺失的引用 |
|---|---|---|
| `tools/AgentSelectionContextTests/AgentSelectionContextTests.csproj` | 0 | 6 (如 `../../Cadoryx.Tests/AgentAuthorContractRetentionTests.cs`) |
| `tools/AnalyticalOffsetNativeProbe/AnalyticalOffsetNativeProbe.csproj` | 1 | 0 |
| `tools/CadRecoveryWindowProbe/MainStatusRecovery/MainStatusRecovery.csproj` | 1 | 0 |
| `tools/CadRecoveryWindowProbe/ViewportRecovery/WpfAutoRecoveryConsumer.csproj` | 1 | 0 |
| `tools/CurrentCadCandidate/MainStatusRecoveryRevision/MainStatusRecoveryRevision.csproj` | 1 | 0 |
| `tools/DirectionalProjectionConsumer/DirectionalProjectionConsumer.csproj` | 1 | 1 (如 `../../artifacts/d8-directional-api-reception1/existing88-source-example.cs`) |
| `tools/EndpointCurvatureProbe/EndpointCurvatureProbe.csproj` | 1 | 0 |
| `tools/ExchangeFixtures/ExchangeFixtures.csproj` | 1 | 0 |
| `tools/ExchangeOccurrenceProbe/ExchangeOccurrenceProbe.csproj` | 2 | 0 |
| `tools/ExchangeSemanticTests/ExchangeSemanticTests.csproj` | 0 | 1 (如 `../../Cadoryx.Tests/ExchangeOccurrenceSemanticTests.cs`) |
| `tools/FiniteContactProbe/FiniteContactProbe.csproj` | 1 | 0 |
| `tools/FiniteSurfaceBranchCandidate/BranchTests.csproj` | 14 | 0 |
| `tools/FiniteSurfaceBranchCandidate/KernelBranchCandidate.csproj` | 14 | 0 |
| `tools/FiniteSurfaceBranchCandidate/revision2/BranchTests.csproj` | 3 | 0 |
| `tools/FiniteSurfaceBranchCandidate/revision2/KernelBranchCandidate.csproj` | 3 | 0 |
| `tools/FiniteSurfaceBranchCandidate/revision3/KernelBranchCandidate.csproj` | 4 | 0 |
| `tools/FiniteSurfaceBranchCandidate/revision4/BranchTests.csproj` | 4 | 0 |
| `tools/FiniteSurfaceBranchCandidate/revision4/KernelBranchCandidate.csproj` | 4 | 0 |
| `tools/FiniteSurfaceFarProbe/FiniteSurfaceFarProbe.csproj` | 1 | 0 |
| `tools/FiniteSurfaceProbe/FiniteSurfaceProbe.csproj` | 1 | 0 |
| `tools/GeneralSurfaceKernelCandidate/Abstractions.csproj` | 31 | 0 |
| `tools/GeneralSurfaceKernelCandidate/Consumer.csproj` | 31 | 0 |
| `tools/GeneralSurfaceKernelCandidate/Kernel.csproj` | 31 | 0 |
| `tools/GeneralSurfaceKernelCandidate/Tests.csproj` | 31 | 3 (如 `../../Cadoryx.Tests/FormatEvolutionTests.cs`) |
| `tools/LmStudioTransportTests/LmStudioTransportTests.csproj` | 0 | 1 (如 `../../Cadoryx.Tests/LmStudioCompletionIntegrityTests.cs`) |
| `tools/M10AssemblyProbe/M10AssemblyProbe.csproj` | 1 | 0 |
| `tools/MixedContactGeometryProbe/MixedContactGeometryProbe.csproj` | 1 | 0 |
| `tools/MixedContactProbe/MixedContactProbe.csproj` | 1 | 0 |
| `tools/ModeledThreadDrawingProbe/ModeledThreadDrawingProbe.csproj` | 1 | 0 |
| `tools/MulticopyExchangeProbe/MulticopyExchangeProbe.csproj` | 1 | 0 |
| `tools/MulticopyHistoryProbe/MulticopyHistoryProbe.csproj` | 1 | 0 |
| `tools/OcctCapabilityProbe/OcctCapabilityProbe.csproj` | 14 | 0 |
| `tools/OffsetWorkflowProbe/OffsetWorkflowProbe.csproj` | 1 | 0 |
| `tools/SlidingContactGeometryProbe/SlidingContactGeometryProbe.csproj` | 1 | 0 |
| `tools/SlidingContactProbe/SlidingContactProbe.csproj` | 1 | 0 |
| `tools/StorageBench/StorageBench.csproj` | 1 | 0 |
| `tools/SurfaceCoefficientProbe/SurfaceCoefficientProbe.csproj` | 3 | 0 |
| `tools/SurfaceTerminationProbe/SurfaceTerminationProbe.csproj` | 1 | 0 |
| `tools/ThreadDrawingProbe/ThreadDrawingProbe.csproj` | 1 | 0 |
| `tools/ThreadHelixProbe/ThreadHelixProbe.csproj` | 4 | 0 |
| `tools/ThreadHoleProbe/ThreadHoleProbe.csproj` | 1 | 0 |
| `tools/ThreadProjectionProbe/ThreadProjectionProbe.csproj` | 1 | 0 |
| `tools/ViewerCapabilityProbe/ViewerCapabilityProbe.csproj` | 1 | 0 |

`integrations/occtsharp-boolean-history` 也是旧 SDK 的补丁，应用不使用。
