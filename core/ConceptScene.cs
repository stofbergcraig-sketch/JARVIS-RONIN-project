using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    // Relationships are authored from the references below. The planner never
    // infers causality, a part list or measured data from search co-occurrence.
    internal static class ConceptScene
    {
        private sealed class Map
        {
            private readonly string title,credit,url;
            private readonly List<StudioPart> points=new List<StudioPart>();
            private readonly List<object> nodes=new List<object>();
            internal Map(string title,string credit,string url,string centre,string summary)
            {
                this.title=title;this.credit=credit;this.url=url;
                Add("centre",centre,"Overview",summary,null);
            }
            internal Map Add(string key,string label,string edge,string note,string parent="centre")
            {
                if(parent!=null && !points.Any(p=>p.Id==parent)) throw new ArgumentException("Missing parent.");
                points.Add(new StudioPart(key,label,note));
                nodes.Add(new {key,label,edge=ScenePlan.Clean(edge,35),parent,note});
                return this;
            }
            internal ScenePlan Finish()
            {
                var data=SceneAsset.Json("data",new {nodes,source=credit,host=new Uri(url).Host});
                var beats=points.Select(p=>new SceneBeat(p.Name,p.Purpose,Math.Max(6,p.Purpose.Length*.054),selection:p.Id)).ToArray();
                var plan=new ScenePlan("diagram",title,credit+" · reference", credit=="WordNet 3.0"?"Offline concept map · dictionary relationships":"Concept map · checked 19 Dec 2026",
                    points.Select(p=>p.Id),new[]{data},beats).Describe(points);
                foreach(var p in points)plan.Cite(p.Id,url);
                return plan;
            }
        }
        internal static ScenePlan Offline(string subject)
        {
            var entry=OfflineLexicon.Senses(subject).FirstOrDefault(row=>row.Length>=10);
            if(entry==null)return null;
            string title=char.ToUpperInvariant(subject[0])+subject.Substring(1);
            var map=new Map(title,"WordNet 3.0","https://wordnet.princeton.edu/",title,entry[2]);
            for(int i=4;i+2<entry.Length;i+=3)
                map.Add("link"+i,entry[i+1],entry[i],entry[i+2]);
            return map.Finish();
        }
        internal static ScenePlan For(string subject)
        {
            switch(subject)
            {
                case "pc": case "pc internals": case "desktop computer": case "computer": case "computers":
                case "computer internals": case "computer hardware": case "inside a computer": case "inside a pc":
                case "computer system": case "gaming pc":
                    return new Map("Inside a computer","Intel · PC components",
                        "https://www.intel.com/content/www/us/en/gaming/resources/how-to-build-a-gaming-pc.html",
                        "Computer","Open a game. Its files come from storage, its working data goes into memory, and two processors share the work.")
                        .Add("cpu","CPU","Runs instructions","The processor handles the game logic. For each frame it works out where objects should be and prepares work for the graphics processor.")
                        .Add("cores","Cores","Inside the CPU","Separate cores can run independent pieces of code at the same time. Some work still has to wait for the previous result.","cpu")
                        .Add("gpu","GPU","Renders frames","The graphics processor runs many calculations in parallel to draw the scene. A slow game can also be waiting for the CPU.")
                        .Add("vram","Video memory","Used by the GPU","A discrete graphics card keeps textures and other frame data close to its processor in video memory.","gpu")
                        .Add("ram","RAM","Holds active data","RAM gives running programmes fast temporary storage. Its contents vanish when power is removed.")
                        .Add("storage","Storage","Retains files","A solid-state drive keeps the game files when the computer is switched off. Loading copies what the game needs into working memory.")
                        .Add("board","Motherboard","Connects parts","The motherboard provides the connections between processor, memory, storage and expansion cards.")
                        .Add("power","Power supply","Feeds the system","The power supply turns mains electricity into the direct current the computer uses.").Finish();
                case "electronics":case "electronic circuit":case "circuit":case "led circuit":case "series circuit":
                    return new Map("A simple LED circuit","SparkFun · resistor applications",
                        "https://learn.sparkfun.com/tutorials/resistors/example-applications",
                        "LED circuit","A simple indicator has one current path. The supply provides a voltage, the LED emits light and a resistor limits the current.")
                        .Add("supply","Supply","Provides voltage","A supply maintains a potential difference. Current flows round the loop when the switch is closed and the LED is forward biased.")
                        .Add("switch","Switch","Opens the loop","An open switch interrupts the only path. Close it and the same current passes through all the series components.")
                        .Add("resistor","Resistor","Limits current","For a first estimate, subtract the LED's forward voltage from the supply voltage. Divide that difference by the target current to find the resistance.")
                        .Add("led","LED","Emits light","The LED conducts in the forward direction and produces light. Its forward voltage depends on the part and the current.").Finish();
                case "gpu":case "gpus":case "graphics card":case "graphics processing unit":case "graphics processor":
                    return new Map("Graphics processing","Intel · GPU fundamentals",
                        "https://www.intel.com/content/www/us/en/products/docs/processors/what-is-a-gpu.html",
                        "GPU","A graphics processor excels when the same calculation can be repeated across many independent inputs.")
                        .Add("cpu","CPU","Submits work","General-purpose code sets up work and sends batches of commands to the GPU.")
                        .Add("parallel","Parallel units","Divide the work","Many small units run similar operations across different pieces of data, such as the pixels in an image.")
                        .Add("memory","Memory","Feeds the units","A discrete GPU usually has dedicated memory. Integrated graphics typically share the computer's main memory.")
                        .Add("frames","Rendering","Builds images","Rendering turns a scene into a frame. The same hardware can run other parallel calculations.")
                        .Add("compute","Compute","Other workloads","Training a neural network involves large arrays of numbers. Calculating many products at once suits this architecture.").Finish();
                case "internet":case "network":case "networks":case "computer networks":case "computer networking":
                case "web":case "world wide web":case "website":case "websites":case "dns":case "http":
                    return new Map("How the web works","MDN · How the web works",
                        "https://developer.mozilla.org/en-US/docs/Learn_web_development/Getting_started/Web_standards/How_the_web_works",
                        "Web request","A web address starts a conversation between a browser and a server. Follow the request from a name to a page.")
                        .Add("browser","Browser","Starts the request","The browser interprets the address and checks whether it already has a usable copy.")
                        .Add("dns","DNS","Resolves names","The browser needs an address for the host. DNS can translate its name into an IP address. A cached answer can save a lookup.")
                        .Add("http","HTTP","Defines messages","The client asks for a resource. The server returns a status and usually some content. HTTPS protects that exchange in transit.")
                        .Add("server","Server","Answers the client","The server can retrieve a file or run application code to produce a response.","http")
                        .Add("packets","Packets","Carry the data","Networks carry the data in packets. The receiving system reconstructs a usable stream of data.")
                        .Add("page","Page","Displays the result","The browser reads the markup. It can request more files for styles, images and scripts.").Finish();
                case "browser":case "rendering a website":case "web browser":case "web browsers":case "browser rendering":case "html":
                    return new Map("From markup to pixels","MDN · How browsers work",
                        "https://developer.mozilla.org/en-US/docs/Web/Performance/Guides/How_browsers_work",
                        "Rendering","A browser builds a document, works out how it should look and paints the result. An update may repeat only some of that work.")
                        .Add("dom","DOM","Document tree","The HTML parser turns elements and their text into a tree that scripts can inspect or change.")
                        .Add("css","CSS","Style rules","Stylesheets describe how matching elements should look. The browser resolves competing rules.")
                        .Add("layout","Layout","Measures boxes","With styles applied, the layout stage works out how large each visible box is and where it belongs.")
                        .Add("paint","Paint","Draws the boxes","Paint records what needs drawing, including text, backgrounds and borders.")
                        .Add("compose","Compositing","Combines layers","Compositing combines layers. The browser can sometimes move a layer without painting its contents again.","paint").Finish();
                case "engine":case "engines":case "car engine":case "petrol engine":case "four stroke engine":
                case "four-stroke engine":case "internal combustion engine":case "otto cycle":
                    return new Map("The four-stroke petrol engine","US Department of Energy",
                        "https://www.energy.gov/eere/vehicles/articles/internal-combustion-engine-basics",
                        "Petrol engine","In a four-stroke petrol engine each cylinder goes through four strokes over two crankshaft revolutions. This is a cycle diagram.")
                        .Add("intake","Intake","01 · Draw in","The piston descends with the inlet open. Air enters the cylinder. When fuel joins it depends on the injection system.")
                        .Add("compression","Compression","02 · Compress","The piston rises with the valves closed, compressing the charge.")
                        .Add("power","Power","03 · Expand","A spark starts combustion near the top. Expanding gases drive the piston down and turn the crankshaft through the connecting rod.")
                        .Add("exhaust","Exhaust","04 · Clear","The exhaust valve opens and the piston pushes out burnt gases. The cylinder is ready to draw air in again.").Finish();
                case "suspension":case "car suspension":case "suspension system":case "shock absorber":case "strut":
                    return new Map("Car suspension","Monroe · shocks and struts",
                        "https://www.monroe.com/en-eu/support/technical-tips/lv/shock-absorbers/shocks-vs-struts.html",
                        "Suspension","The spring carries the load. The damper controls the bounce. A strut can do another job as part of the suspension structure.")
                        .Add("spring","Spring","Stores energy","A bump compresses the spring. As it extends again it releases stored energy, which would otherwise keep the body bouncing.")
                        .Add("shock","Damper","Slows movement","Hydraulic resistance converts some of the motion into heat. It resists movement as the suspension compresses and rebounds.")
                        .Add("strut","Strut","Supports geometry","A strut is also a structural member. In a strut suspension its mounting helps locate the wheel.")
                        .Add("tyre","Tyre","Road contact","Controlling the wheel's motion helps the tyre follow an uneven road surface.").Finish();
                case "solar":case "solar electricity":case "solar panels":case "solar panel":case "solar cell":
                case "photovoltaics":case "solar power":
                    return new Map("Solar power","US Department of Energy · Photovoltaics",
                        "https://www.energy.gov/cmei/systems/solar-photovoltaic-technology-basics",
                        "Solar power","A photovoltaic cell converts energy from light into electricity. Scale comes from connecting cells and panels together.")
                        .Add("light","Light","Supplies energy","The semiconductor absorbs some of the incident light. Reflected or transmitted light does not contribute to that conversion.")
                        .Add("cell","Cell","Moves charge","Light can free charge carriers. The cell separates them and contacts collect current when a circuit is connected.")
                        .Add("panel","Panel","Groups cells","A module connects cells electrically and protects them from the weather.")
                        .Add("array","Array","Groups panels","Connecting modules into an array combines their output. This is a diagram of the principle, without a power estimate.")
                        .Add("inverter","Inverter","Converts output","The cells produce direct current. An inverter can convert it to alternating current for a building or the grid.").Finish();
                case "water cycle":case "hydrological cycle":case "rain":case "rainfall":
                    return new Map("The water cycle","US Geological Survey",
                        "https://www.usgs.gov/special-topics/water-science-school/science/water-cycle",
                        "Water cycle","There is no single starting point. Water moves between the atmosphere, surface and ground along many different paths.")
                        .Add("evaporation","Evaporation","Into the air","Energy turns liquid water into water vapour. Plants also release water vapour through transpiration.")
                        .Add("clouds","Condensation","Forms clouds","As humid air cools, water vapour can condense into cloud droplets. Clouds can also contain ice crystals.")
                        .Add("rain","Precipitation","Falls to Earth","When drops or ice particles grow large enough, they fall as rain, snow or other precipitation.")
                        .Add("rivers","Runoff","Across land","Water can move downhill over the surface and feed streams, rivers and lakes.")
                        .Add("aquifer","Groundwater","Beneath land","Some water seeps into the ground. It can move through connected pores and fractures and return to the surface at springs.").Finish();
                case "3d printing":case "additive manufacturing":case "3d printer":case "manufacturing":
                    return new Map("Additive manufacturing","TWI · additive manufacturing",
                        "https://www.twi-global.com/technical-knowledge/faqs/what-is-additive-manufacturing",
                        "3D printing","Additive manufacturing builds a part from a digital model. The process adds material in layers.")
                        .Add("cad","CAD","Defines the shape","The digital model describes the intended shape. Its orientation affects the supports needed and the surface finish.")
                        .Add("slice","Slicing","Creates layers","Slicing software takes cross sections through the model and prepares instructions for the machine.")
                        .Add("build","Deposition","Forms a layer","In material extrusion a nozzle deposits material along a path. Other methods fuse powder or cure liquid resin.")
                        .Add("finish","Finishing","Prepares the part","Some processes require support removal or curing. Measure the finished part against the important dimensions.").Finish();
                default:return null;
            }
        }
    }
}
