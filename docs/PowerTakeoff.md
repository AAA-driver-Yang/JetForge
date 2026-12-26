# 发动机取功与机械接口

进入发动机设计器，点击左侧第二项“取功与发电”，调节后点击“应用”保存到当前发动机。页面显示按请求功率估算的输出。仅能在编辑器的设计器中选择高压轴、低压轴或自由涡轮并设置功率及分配比例。飞行右键菜单只显示实际取功、入网电量和机械输出。粗调 MW × 1000 + 微调 kW 为请求功率，默认 0。单轴和简化模式共用 N1，双轴高压取 N2，三轴高压取 N3。设置保存在零件上。电池需与发动机连通。

等效喷流功率 P = F(V + F/(2ṁ))。用燃料热功率的 40% 限制可用功率，轴系传动效率取 95%。高低压轴最多取可用功率的 25% × 归一化转速平方，自由涡轮最多取 85%。从喷流扣除输入功率后反算推力，燃油流量保持不变。以上均为游戏近似，未解独立转子动态或级间匹配。

默认 1 EC = 800 kJ。编辑 GameData/JetForge/Power.cfg 中的 kJPerEC 可调整换算，保存后重启游戏。使用正数，小数点用英文句点，缺失或无效值回退至 800。该参数只影响发电量，发电效率 90%。实际取功 100 kW，发电占比 60% 时，发电 0.0675 EC/s，机械输出 40 kW，发电损耗 6 kW。入网显示 KSP 接受的电量速率。固定负载模式下，电池满或机械输出未领取时余量耗散，仍扣推力。

## 转子模组接入

引用 JetForge.dll，取得同一载具上指定的 JetForge.KSP.ModuleJetForgeEngine 实例 engine。在飞行物理更新中调用，每步一次，最好在发动机更新后执行。

~~~cs
double dt = TimeWarp.fixedDeltaTime;
double receivedKJ = engine.TakeMechanicalEnergyKJ(demandKW * dt);
double deliveredKW = dt > 0 ? receivedKJ / dt : 0;
~~~

MechanicalPowerKW 是分配的总功率。AvailableMechanicalEnergyKJ 是本次供能剩余额度。只使用 TakeMechanicalEnergyKJ 的返回值做功，多个消费者先到先得。每次发动机物理更新刷新额度，旧余额作废。更新顺序较早的消费者可能拿到上一拍余额。无自动传动连接、转速匹配或扭矩限制，消费端自行处理。停机、熄火或载具打包时接口返回零。
